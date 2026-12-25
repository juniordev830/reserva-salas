# Roteiro de manutenção — Reserva Salas

## O que o código faz

Núcleo .NET de reserva de salas e prevenção de conflitos, além de API e cliente web experimentais independentes dos arquivos JSON. Não há sistema web publicado.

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

## Verificação da API e interface web

Siga o [ambiente de execução](EXECUCAO.md) apenas com banco descartável. O teste [HTTP](../tests/api_integration.py) usa porta 5098 e uma chave efêmera `Jwt__Key`, com esquema aplicado a um banco novo: autorização, rejeição de sujeitos inválidos e ambíguos, privacidade do cancelamento (404), precisão de microssegundos, concorrência por sala e intervalos adjacentes. Não o execute em banco com dados reais. A interface usa `npm ci`, `npm run build` e `npm run test:browser` (Chromium instalado), com respostas fictícias de duas sessões alternadas.

## Próxima melhoria útil

Antes de uso coletivo, definir calendário e regras da versão web, recuperação do banco, auditoria, política de proteção de dados e homologação de identidade OIDC. A concorrência transacional e a autorização com credenciais locais de teste já têm cobertura, mas não substituem essas verificações.

### Antes de abrir PR

- [ ] Teste ou exemplo reproduzível para a alteração.
- [ ] README atualizado se o comando ou escopo mudou.
- [ ] Dados privados e segredos fora do controle de versão.
- [ ] Revisão em branch, sem merge automático.

## Recuperação PostgreSQL experimental

No CI, após a integração HTTP com PostgreSQL descartável, execute `tests/postgres_recovery.py` conforme [procedimento de execução](EXECUCAO.md#backup-e-recuperação-postgresql-local). O exercício usa bancos novos e compara a origem antes e depois, sem dados reais. O backup JSON da biblioteca e a recuperação lógica PostgreSQL são independentes.
