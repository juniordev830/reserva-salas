"""Create only a reproducible internal source candidate."""
import argparse
import hashlib
from pathlib import Path
import zipfile

ROOT = Path(__file__).resolve().parents[1]
FILES = (
    '.env.example',
    '.github/workflows/ci.yml',
    '.gitignore',
    'Dockerfile',
    'README.md',
    'docker-compose.yml',
    'docs/CANDIDATO.md',
    'docs/ENGENHARIA_REVERSA.md',
    'docs/EXECUCAO.md',
    'docs/GUIA_DE_VALIDACAO.md',
    'docs/PLANO_DE_EVOLUCAO.md',
    'docs/REGRAS_DE_RESERVA.md',
    'docs/specs/primeira-vaga-por-capacidade.md',
    'docs/specs/reagendar-com-grupo.md',
    'docs/specs/resumo-por-deslocamento.md',
    'examples/Consumer/Consumer.csproj',
    'examples/Consumer/Program.cs',
    'frontend/index.html',
    'frontend/package-lock.json',
    'frontend/package.json',
    'frontend/scripts/smoke-session.mjs',
    'frontend/src/main.tsx',
    'frontend/src/style.css',
    'frontend/src/vite-env.d.ts',
    'frontend/tsconfig.json',
    'scripts/candidate.py',
    'scripts/postgres_backup.py',
    'scripts/test_candidate.py',
    'src/ReservaSalas.Api/BookingDb.cs',
    'src/ReservaSalas.Api/InitialSchema.cs',
    'src/ReservaSalas.Api/Program.cs',
    'src/ReservaSalas.Api/ReservaSalas.Api.csproj',
    'src/ReservaSalas.Api/packages.lock.json',
    'src/ReservaSalas/AgendaSalas.cs',
    'src/ReservaSalas/ArquivoAgenda.cs',
    'src/ReservaSalas/Domain.cs',
    'src/ReservaSalas/ReservaSalas.csproj',
    'src/ReservaSalas/packages.lock.json',
    'tests/ReservaSalas.Tests/AgendaSalasTests.cs',
    'tests/ReservaSalas.Tests/Program.cs',
    'tests/ReservaSalas.Tests/ReservaSalas.Tests.csproj',
    'tests/ReservaSalas.UnitTests/ReservaSalas.UnitTests.csproj',
    'tests/ReservaSalas.UnitTests/ReservaTests.cs',
    'tests/ReservaSalas.UnitTests/Usings.cs',
    'tests/ReservaSalas.UnitTests/packages.lock.json',
    'tests/api_integration.py',
    'tests/postgres_recovery.py',
)

def build(destination):
    entries = {}
    for name in FILES:
        source = ROOT / name
        if not source.is_file() or source.resolve() != source:
            raise ValueError("Arquivo permitido ausente ou não regular")
        entries[name] = source.read_bytes()
    entries["SHA256SUMS"] = "".join(
        f"{hashlib.sha256(data).hexdigest()}  {name}\n"
        for name, data in sorted(entries.items())
    ).encode()
    with zipfile.ZipFile(destination, "x") as bundle:
        for name, data in sorted(entries.items()):
            info = zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0))
            info.create_system = 3
            info.external_attr = 0o100644 << 16
            bundle.writestr(info, data)
    return hashlib.sha256(destination.read_bytes()).hexdigest()

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    print(build(args.output))
