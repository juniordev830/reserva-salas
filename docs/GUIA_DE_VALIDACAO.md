# Roteiro de manutenção — Reserva Salas

## O que o código faz

Núcleo .NET de reserva de salas e prevenção de conflitos, sem sistema web publicado.

## Arquivos de referência

`src/ReservaSalas/Domain.cs`, `src/ReservaSalas/AgendaSalas.cs`, `src/ReservaSalas/ArquivoAgenda.cs` e `tests/ReservaSalas.Tests/`.

## Executar verificações

`dotnet build src/ReservaSalas/ReservaSalas.csproj`; `dotnet run --project tests/ReservaSalas.Tests/ReservaSalas.Tests.csproj`.

Use ambiente local e dados fictícios. O CI complementa, mas não substitui a inspeção do comportamento e das entradas de fronteira.

## Testes que não podem regredir

Validar reservas coincidentes, adjacentes, término anterior ao início, sala inexistente e remoção de recurso com reserva ativa.

| Cenário | Verificação executável |
| --- | --- |
| Cadastro, conflito, adjacência e capacidade | API da biblioteca, suíte de agenda e smoke legado |
| Reagendar sem trocar ID; destino ocupado permanece intacto | Testes de reagendamento atômico e transferência entre recursos |
| Consulta, disponibilidade e resumo por deslocamento/limites | Testes de janelas livres, primeira vaga e resumo |
| Cancelar, reservar novamente, salvar e reabrir | `HistoricoCancelamentosPersistido`: recibos v2 separados de ativos, sem responsável ou tamanho de grupo, cancelamento repetido e sequência |
| Leitura v1 e rejeição de snapshots inválidos | Testes de migração, id duplicado/colisão, ausência de coleção obrigatória, campos desconhecidos ou repetidos e preservação dos bytes |
| Concorrência legada | 64 tentativas concorrentes em período ocupado; apenas uma aceita |

Use a configuração Release para repetir a mesma compilação do CI:
```bash
dotnet build src/ReservaSalas/ReservaSalas.csproj --configuration Release
dotnet run --project tests/ReservaSalas.Tests/ReservaSalas.Tests.csproj --configuration Release
```
A suíte imprime o número efetivamente executado de verificações da agenda e o resultado do smoke legado. O histórico não implica auditoria autenticada: o recibo não registra ator nem instante da operação, somente o intervalo cancelado.

## Próxima melhoria útil

Antes de uso coletivo, definir timezone, concorrência transacional, calendário de salas e autenticação.

### Antes de abrir PR

- [ ] Teste ou exemplo reproduzível para a alteração.
- [ ] README atualizado se o comando ou escopo mudou.
- [ ] Dados privados e segredos fora do controle de versão.
- [ ] Revisão em branch, sem merge automático.
