# Engenharia reversa e estudo — Reserva Salas

## Objetivo e fluxo

Disponibilidade, reserva de recursos e armazenamento local. Domain.cs aplica a regra de conflito. AgendaSalas.cs organiza recursos e consultas, e ArquivoAgenda.cs cuida das entradas e saídas do JSON.

**Tecnologias identificadas** · C#, .NET 8 na biblioteca; ASP.NET Core, EF Core e PostgreSQL na API independente; React e TypeScript na interface experimental.

**Revisão histórica da biblioteca** · `2e2a61950a7d`. A API experimental foi adicionada posteriormente, sem importar snapshots.

## Mapa do código

| Caminho | Papel de leitura | Símbolos selecionados |
| --- | --- | --- |
| [src/ReservaSalas/AgendaSalas.cs](../src/ReservaSalas/AgendaSalas.cs) | Implementação | `ReservaSalas`, `RecursoInfo`, `ReservaDetalhada`, `ResumoAgenda`, `AgendaSalas`, `CadastrarRecurso`, `ValidarPeriodo`, `ValidarReserva`, `Cancelar` |
| [src/ReservaSalas/ArquivoAgenda.cs](../src/ReservaSalas/ArquivoAgenda.cs) | Implementação | `ReservaSalas`, `ArquivoAgenda`, `Documento`, `Salvar`, `ValidarCaminho`, `Carregar`, `LerLimitado`, `CaminhoPadrao` |
| [src/ReservaSalas/Domain.cs](../src/ReservaSalas/Domain.cs) | Implementação | `ReservaSalas`, `IntervaloLivre`, `Reserva`, `ReservaService`, `VerificarDisponibilidade`, `Cancelar`, `Criar`, `NormalizarRecurso`, `Conflita` |

| [src/ReservaSalas.Api/Program.cs](../src/ReservaSalas.Api/Program.cs) | Entrada HTTP e segurança | `Actor`, `IsAdmin`, autorização por sujeito, transação serializável, cancelamento filtrado por dono |
| [src/ReservaSalas.Api/BookingDb.cs](../src/ReservaSalas.Api/BookingDb.cs) e [InitialSchema.cs](../src/ReservaSalas.Api/InitialSchema.cs) | Persistência PostgreSQL | entidades salas/reservas, relacionamento, restrições, exclusão de intervalos GiST |
| [frontend/src/main.tsx](../frontend/src/main.tsx) | Cliente local | token em memória, requisições associadas à sessão, cancelamento de chamadas ao trocar token |

## Configuração e referências

Ambiente e dependências: [src/ReservaSalas/ReservaSalas.csproj](../src/ReservaSalas/ReservaSalas.csproj), [tests/ReservaSalas.Tests/ReservaSalas.Tests.csproj](../tests/ReservaSalas.Tests/ReservaSalas.Tests.csproj).

Referências existentes: [docs/GUIA_DE_VALIDACAO.md](GUIA_DE_VALIDACAO.md).

## Roteiro de estudo e desenvolvimento

1. Comece pelo fluxo descrito acima e localize seus pontos de entrada no mapa. Acompanhe uma entrada válida até a transformação ou a resposta.
2. Abra um teste relacionado ao fluxo e descreva qual regra ele protege. Compare o tratamento esperado para entradas válidas, inválidas e nos limites.
3. Ao adicionar uma regra, determine qual módulo controla o dado e cubra o caso nesse nível. Em seguida, confira o efeito no comando, na API ou na interface de entrada.

**Pergunta de entrevista**

Como confirmaria que uma reserva restaurada do disco respeita as mesmas regras de uma reserva nova?

## Testes versionados

Arquivos para começar a leitura dos cenários de teste: [tests/ReservaSalas.Tests/AgendaSalasTests.cs](../tests/ReservaSalas.Tests/AgendaSalasTests.cs), [tests/ReservaSalas.Tests/Program.cs](../tests/ReservaSalas.Tests/Program.cs).

Os comandos e versões de runtime usados no CI ficam em [.github/workflows/ci.yml](../.github/workflows/ci.yml).

[Voltar ao README](../README.md).
