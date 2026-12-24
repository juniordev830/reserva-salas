"""Create only a reproducible internal source candidate."""
import argparse
import hashlib
from pathlib import Path
import zipfile

ROOT = Path(__file__).resolve().parents[1]
FILES = (
    "README.md", "docs/CANDIDATO.md", "docs/ENGENHARIA_REVERSA.md",
    "docs/GUIA_DE_VALIDACAO.md", "docs/REGRAS_DE_RESERVA.md",
    "docs/specs/primeira-vaga-por-capacidade.md", "docs/specs/reagendar-com-grupo.md",
    "docs/specs/resumo-por-deslocamento.md", "examples/Consumer/Consumer.csproj",
    "examples/Consumer/Program.cs", "src/ReservaSalas/AgendaSalas.cs",
    "src/ReservaSalas/ArquivoAgenda.cs", "src/ReservaSalas/Domain.cs",
    "src/ReservaSalas/ReservaSalas.csproj",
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
