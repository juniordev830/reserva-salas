"""Create one private, non-overwriting PostgreSQL custom archive (local POSIX)."""
import argparse
import os
from pathlib import Path
import re
import secrets
import stat
import subprocess


def connection_environment():
    # Allow ordinary local database identifiers, not connection strings/URLs.
    # Explicit settings prevent an unintended default DB or service.
    env = {key: value for key, value in os.environ.items()
           if not key.startswith("PG")}
    values = {key: os.environ.get(key, "")
              for key in ("PGHOST", "PGPORT", "PGDATABASE", "PGUSER")}
    if (values["PGHOST"] not in ("127.0.0.1", "::1")
            or not re.fullmatch(r"[0-9]{1,5}", values["PGPORT"])
            or not 1 <= int(values["PGPORT"]) <= 65535
            or not all(re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]{0,62}", values[k])
                       for k in ("PGDATABASE", "PGUSER"))):
        raise ValueError("Informe PGHOST loopback, PGPORT, PGDATABASE e PGUSER explícitos")
    env.update(values)
    for key in ("PGPASSFILE", "PGPASSWORD"):
        if key in os.environ:
            env[key] = os.environ[key]
    env["PGCONNECT_TIMEOUT"] = "10"
    env["LC_ALL"] = "C"
    return env


def check_client_major(env):
    # Newer dump clients can emit configuration unsupported by an older
    # restoration server (for example transaction_timeout). Require the same
    # major for this local same-version recovery workflow.
    def output(command):
        return subprocess.run(command, env=env, stdout=subprocess.PIPE,
                              stderr=subprocess.DEVNULL, check=True,
                              text=True, timeout=15).stdout.strip()

    server = int(output(["psql", "-X", "-w", "-Atc", "SHOW server_version_num"])) // 10000
    for tool in ("pg_dump", "pg_restore"):
        match = re.search(r"\(PostgreSQL\) (\d+)\.", output([tool, "--version"]))
        if not match or int(match.group(1)) != server:
            raise ValueError("Use clientes PostgreSQL da mesma versão principal do servidor")


def create_backup(destination):
    env = connection_environment()
    destination = Path(destination).absolute()
    parent = destination.parent
    if parent.resolve(strict=True) != parent:
        raise ValueError("Use uma pasta privada real, sem links simbólicos")
    # Pin the parent for file operations; the caller must control its ancestors.
    directory = os.open(parent, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
    temp = None
    try:
        info = os.fstat(directory)
        if info.st_uid != os.geteuid() or stat.S_IMODE(info.st_mode) & 0o077:
            raise ValueError("A pasta do backup deve pertencer ao usuário e ser privada (0700)")
        name = destination.name
        try:
            os.stat(name, dir_fd=directory, follow_symlinks=False)
        except FileNotFoundError:
            pass
        else:
            raise FileExistsError("O destino já existe")
        check_client_major(env)
        # A new private file, even with an unsafe caller umask.
        candidate = ".reserva-" + secrets.token_hex(16) + ".tmp"
        fd = os.open(candidate, os.O_CREAT | os.O_EXCL | os.O_RDWR | os.O_NOFOLLOW,
                     0o600, dir_fd=directory)
        temp = candidate
        with os.fdopen(fd, "w+b") as output:
            os.fchmod(output.fileno(), 0o600)
            subprocess.run(["pg_dump", "--no-password", "--format=custom",
                            "--no-owner", "--no-privileges"],
                           env=env, stdout=output, stderr=subprocess.DEVNULL,
                           check=True, timeout=120)
            output.seek(0)
            # Check that the custom archive header and table of contents are readable.
            # This is not a substitute for an actual restore drill.
            subprocess.run(["pg_restore", "--list"], env=env, stdin=output,
                           stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                           check=True, timeout=120)
            os.fsync(output.fileno())
        # Link into place atomically without replacing even a raced destination.
        os.link(temp, name, src_dir_fd=directory, dst_dir_fd=directory,
                follow_symlinks=False)
        os.fsync(directory)
    finally:
        try:
            if temp is not None:
                os.unlink(temp, dir_fd=directory)
                os.fsync(directory)
        finally:
            os.close(directory)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path, help="new path inside a private directory")
    args = parser.parse_args()
    try:
        create_backup(args.output)
    except (ValueError, OSError, subprocess.SubprocessError):
        # Do not propagate diagnostics with names, paths, records or credentials.
        parser.exit(1, "Backup não concluído; confira configuração, destino e acesso. "
                       "Se o destino existe, preserve-o e verifique antes de repetir.\n")
    print("Backup criado e índice do arquivo verificado.")


if __name__ == "__main__":
    main()
