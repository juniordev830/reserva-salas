"""Exercise backup recovery only on an explicitly disposable loopback database."""
import concurrent.futures
import hashlib
import os
from pathlib import Path
import re
import shlex
import shutil
import subprocess
import sys
import tempfile
import uuid

# Import the real entry point from the extracted source candidate.
SCRIPT = Path(__file__).resolve().parents[1] / "scripts" / "postgres_backup.py"


def run(command, *, env=None, ok=True, input=None):
    result = subprocess.run(command, env=env, input=input, capture_output=True, timeout=150)
    if (result.returncode == 0) != ok:
        # Never include PostgreSQL diagnostics containing record values or credentials.
        raise AssertionError(f"{command[0]}: unexpected exit {result.returncode}")
    return result


def sql(db, statement, *, ok=True):
    env = dict(os.environ, PGDATABASE=db)
    return run(["psql", "-X", "-w", "-v", "ON_ERROR_STOP=1", "-At", "-c", statement],
               env=env, ok=ok).stdout


def fingerprint(db):
    # Includes retained records, exact UTC instants, schema history, identity counters,
    # constraints and extension version. No row content is printed.
    return hashlib.sha256(sql(db, '''
        SET TIME ZONE 'UTC';
        SELECT coalesce(jsonb_agg(to_jsonb(r) ORDER BY r."Id"),'[]'::jsonb) FROM "Rooms" r;
        SELECT coalesce(jsonb_agg(to_jsonb(b) ORDER BY b."Id"),'[]'::jsonb) FROM "Bookings" b;
        SELECT coalesce(jsonb_agg(to_jsonb(m) ORDER BY m."MigrationId"),'[]'::jsonb)
          FROM "__EFMigrationsHistory" m;
        SELECT last_value, is_called FROM "Rooms_Id_seq";
        SELECT last_value, is_called FROM "Bookings_Id_seq";
        SELECT conrelid::regclass, conname, pg_get_constraintdef(oid)
          FROM pg_constraint WHERE conrelid IN ('"Rooms"'::regclass, '"Bookings"'::regclass)
          ORDER BY conrelid::regclass::text, conname;
        SELECT extname, extversion FROM pg_extension WHERE extname = 'btree_gist';
    ''')).hexdigest()


def backup(path, *, ok=True, env=None):
    return run([sys.executable, str(SCRIPT), str(path)], env=env, ok=ok)


def main():
    if (os.environ.get("RESERVA_RECOVERY_TEST") != "1"
            or os.environ.get("PGHOST") != "127.0.0.1"
            or os.environ.get("PGDATABASE") != "reservas"
            or os.environ.get("PGUSER") != "reservas"
            or not re.fullmatch(r"[0-9]{1,5}", os.environ.get("PGPORT", ""))):
        raise SystemExit("Only the disposable reservas loopback database is supported")
    source = os.environ["PGDATABASE"]
    # The previous API integration must have inserted data, otherwise the drill
    # cannot prove recovery of real persisted reservations.
    assert int(sql(source, 'SELECT count(*) FROM "Rooms"')) > 0
    assert int(sql(source, 'SELECT count(*) FROM "Bookings"')) > 0
    before = fingerprint(source)
    targets = []
    try:
        with tempfile.TemporaryDirectory(prefix="reserva-recovery-") as directory:
            root = Path(directory)
            destination = root / "reservas.dump"
            original_umask = os.umask(0)
            try:
                backup(destination)
            finally:
                os.umask(original_umask)
            assert destination.stat().st_mode & 0o777 == 0o600
            original = destination.read_bytes()
            assert original.startswith(b"PGDMP"), "not a custom-format PostgreSQL dump"
            backup(destination, ok=False)
            assert destination.read_bytes() == original
            existing = root / "existing.dump"
            existing.write_bytes(b"sentinel")
            link = root / "link.dump"
            link.symlink_to(existing)
            backup(link, ok=False)
            assert link.is_symlink() and existing.read_bytes() == b"sentinel"
            hardlink = root / "hardlink.dump"
            os.link(existing, hardlink)
            backup(hardlink, ok=False)
            assert existing.read_bytes() == b"sentinel"
            alias = root / "alias"
            alias.symlink_to(root, target_is_directory=True)
            backup(alias / "escaped.dump", ok=False)
            assert not (root / "escaped.dump").exists()
            loose = root / "loose"
            loose.mkdir()
            loose.chmod(0o755)
            backup(loose / "public.dump", ok=False)
            assert not list(loose.iterdir())
            missing = "does_not_exist_" + uuid.uuid4().hex
            names_before = set(root.iterdir())
            backup(root / "failed.dump", ok=False, env=dict(os.environ, PGDATABASE=missing))
            assert set(root.iterdir()) == names_before, "failed connection left temporary files"
            # Reproduce the unsafe client/server combination without actually
            # producing an archive incompatible with the source's major version.
            tools = root / "test-bin"
            tools.mkdir()
            fake_restore = tools / "pg_restore"
            fake_restore.write_text("#!/bin/sh\nprintf 'pg_restore (PostgreSQL) 18.7\\n'\n")
            fake_restore.chmod(0o700)
            test_env = dict(os.environ, PATH=str(tools) + os.pathsep + os.environ["PATH"])
            backup(root / "mismatch.dump", ok=False, env=test_env)
            assert not (root / "mismatch.dump").exists()
            fake_restore.unlink()
            # Simulate a subprocess failure after the private temporary file
            # has been created. Remain on the actual client's major version.
            fake_dump = tools / "pg_dump"
            real_dump = shlex.quote(shutil.which("pg_dump"))
            fake_dump.write_text("#!/bin/sh\n"
                                 f'if [ "$1" = "--version" ]; then exec {real_dump} "$@"; fi\n'
                                 "printf 'partial dump'; exit 1\n")
            fake_dump.chmod(0o700)
            backup(root / "failed.dump", ok=False, env=test_env)
            assert not (root / "failed.dump").exists()
            assert not list(root.glob(".reserva-*.tmp")), "failed dump left temporary files"
            raced = root / "raced.dump"
            with concurrent.futures.ThreadPoolExecutor(2) as pool:
                codes = list(pool.map(
                    lambda _: subprocess.run([sys.executable, str(SCRIPT), str(raced)],
                                             capture_output=True, timeout=150).returncode,
                    range(2)))
            assert sorted(codes) == [0, 1], "two publishers claimed the same destination"
            run(["pg_restore", "--list"], input=raced.read_bytes())
            assert not list(root.glob(".reserva-*.tmp"))

            for damaged in (False, True):
                target = "reserva_recovery_" + uuid.uuid4().hex
                # Never reuse a database, import into the source, or use --clean.
                run(["createdb", "-w", "--template=template0", target])
                targets.append(target)
                env = dict(os.environ, PGDATABASE=target)
                archive = destination
                if damaged:
                    archive = root / "truncated.dump"
                    archive.write_bytes(original[:len(original)//2])
                run(["pg_restore", "-w", "--single-transaction", "--exit-on-error",
                     "--no-owner", "--no-privileges", "--dbname", target],
                    env=env, ok=not damaged, input=archive.read_bytes())
                if damaged:
                    assert sql(target, "SELECT to_regclass('public.\"Rooms\"') IS NULL") == b"t\n"
                    continue
                assert fingerprint(target) == before, "restore changed data, sequence or schema"
                # Verify the restored database still enforces room conflict exclusion.
                conflict = run(["psql", "-X", "-w", "-v", "ON_ERROR_STOP=1", "-v",
                                "VERBOSITY=verbose", "-c", '''
                     INSERT INTO "Bookings" ("RoomId", "StartsAt", "EndsAt", "OwnerId")
                     SELECT "RoomId", "StartsAt", "EndsAt", 'fictitious-recovery-test'
                     FROM "Bookings" LIMIT 1'''], env=env, ok=False)
                assert b"23P01" in conflict.stderr, "not an exclusion violation"
                max_id = int(sql(target, 'SELECT max("Id") FROM "Bookings"'))
                new_id = int(sql(target, '''
                     INSERT INTO "Bookings" ("RoomId", "StartsAt", "EndsAt", "OwnerId")
                     SELECT "RoomId", "EndsAt", "EndsAt" + interval '1 hour',
                            'fictitious-recovery-test'
                     FROM "Bookings" ORDER BY "EndsAt" DESC LIMIT 1 RETURNING "Id";
                ''').splitlines()[0])
                assert new_id > max_id, "identity did not continue"
            assert destination.read_bytes() == original
            assert fingerprint(source) == before, "backup or recovery changed the source"
            print("OK: matched major versions, private backup, exclusive destination, path safety, failed dump cleanup, "
                  "restored rows/schema/identities, conflict guard, damaged archive rollback, unchanged source")
    finally:
        # Drop only the uniquely named disposable databases created successfully above.
        for target in targets:
            run(["dropdb", "-w", target])


if __name__ == "__main__":
    main()
