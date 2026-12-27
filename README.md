# Reserva Salas

**Navegação** · [Estado atual](#estado-atual) · [Funcionalidades da agenda detalhada](#funcionalidades-da-agenda-detalhada) · [Tecnologias implementadas](#tecnologias-implementadas) · [Primeiro uso](#primeiro-uso) · [Código e estudo](docs/ENGENHARIA_REVERSA.md)

Reserva de salas e equipamentos com controle de conflitos, agenda diária, consulta de disponibilidade e persistência local em JSON.

## Estado atual

Aplicação de domínio em C# / .NET 8. O núcleo legado mantém reservas em memória com prevenção de conflitos e cancelamento. O módulo `AgendaSalas` adiciona cadastro de recursos, agenda com horários, reagendamento, consulta de disponibilidade e snapshots JSON locais. A [API experimental e o cliente React](docs/EXECUCAO.md) usam PostgreSQL e operam de forma independente dos arquivos da agenda.

### Mapa de arquitetura

```mermaid
flowchart TD
    subgraph entrada["Uso da biblioteca .NET 8"]
        cliente("Aplicação C# consumidora<br/>chamadas aos serviços")
    end
    subgraph regras["Núcleos independentes"]
        legado("Reservas simples e conflitos<br/>Domain.cs · ReservaService")
        agenda("Cadastro, rótulos legíveis, vagas e prévia de reagendamento<br/>AgendaSalas.cs · AgendaSalas")
    end
    subgraph disco["Persistência local opcional"]
        arquivo("Leitura, inspeção e gravação validadas, sem link final<br/>ArquivoAgenda.cs")
        json("Snapshot v1/v2 local<br/>ativos e recibos de cancelamento")
        copia("Backup validado<br/>destino exclusivo")
    end
    subgraph web["Aplicação web experimental (independente)"]
        navegador("React · token em memória<br/>frontend/src/main.tsx")
        api("ASP.NET Core · JWT + público exato + sujeito<br/>src/ReservaSalas.Api/Program.cs")
        db("EF Core + PostgreSQL<br/>BookingDb.cs · InitialSchema.cs")
        dump("Cópia lógica privada<br/>scripts/postgres_backup.py")
        restored("Banco descartável separado<br/>restauração verificada")
        db -.->|pg_dump, leitura consistente| dump
        dump -.->|pg_restore, transação única| restored
        navegador -->|HTTP loopback autenticado| api
        api -->|transação serializável e exclusão GiST| db
    end
    cliente -->|cria e cancela reservas simples| legado
    cliente -->|cadastro e consulta detalhada| agenda
    cliente -.->|salva ou abre agenda sob pedido| arquivo
    arquivo <-->|exporta e restaura estado| agenda
    arquivo <-->|lê e grava snapshot| json
    arquivo -->|valida e copia bytes| copia

    classDef ui fill:#DCECFB,stroke:#587B9A,color:#172C42
    classDef domain fill:#DDF2E6,stroke:#498467,color:#193B2C
    classDef disk fill:#FBE8D7,stroke:#A07146,color:#462D1A
    class cliente,navegador ui
    class legado,agenda,api domain
    class arquivo,json,copia,db,dump,restored disk
    style entrada fill:#F0F7FD,stroke:#587B9A,color:#172C42,rx:12,ry:12
    style regras fill:#EFF8F2,stroke:#498467,color:#193B2C,rx:12,ry:12
    style disco fill:#FFF4E8,stroke:#A07146,color:#462D1A,rx:12,ry:12
    style web fill:#F0F7FD,stroke:#587B9A,color:#172C42,rx:12,ry:12
```

No código: [núcleo legado](src/ReservaSalas/Domain.cs),
[agenda detalhada](src/ReservaSalas/AgendaSalas.cs) e
[snapshots locais](src/ReservaSalas/ArquivoAgenda.cs).
A persistência em JSON é usada pela agenda detalhada, não pelo núcleo legado.
A [API web](src/ReservaSalas.Api/Program.cs) usa o [esquema PostgreSQL](src/ReservaSalas.Api/InitialSchema.cs) separado; não replica os horários, lotações ou recibos da biblioteca. A API exige o público JWT exato (inclusive maiúsculas e barra final) e sujeito inequívoco, e limita cancelamentos ao próprio responsável ou administrador. Cancelamento alheio e inexistente retornam 404. O cadastro de salas da API compartilha a validação textual de rótulos legíveis com a biblioteca, sem alterar seus limites de lotação.

## Funcionalidades da agenda detalhada

- Recursos com código, descrição e capacidade (1 a 500 pessoas). Use `AtualizarRecurso(codigo, descricao, capacidade)` para corrigir a descrição ou ajustar a lotação sem recadastrar a sala. O código e as reservas não mudam; reduzir a lotação abaixo do tamanho de um grupo já reservado é rejeitado sem alterar a sala.
- Reservas com `DateTimeOffset`, entre 08h e 20h, com duração de 15 minutos a 12 horas.
- Prevenção de conflitos, reagendamento atômico, cancelamento e filtros.
- Na agenda detalhada, `Cancelar(id)` libera o horário e registra um recibo mínimo; `Cancelamentos()` consulta os recibos por ID, separados das reservas ativas. Cada recibo conserva ID, código do recurso e intervalo originalmente reservado, sem nome do responsável nem quantidade de participantes. O cancelamento repetido é rejeitado e o histórico continua acessível mesmo se o recurso for removido. O núcleo legado continua removendo reservas em memória, sem histórico persistente.
- A agenda detalhada move uma reserva para outro recurso via `Reagendar(id, novoRecurso, inicio, fim)`. O ID, o responsável e os participantes são preservados. Se o destino estiver ocupado ou não tiver capacidade suficiente, a reserva original permanece intacta.
- Consulta de horários livres em intervalos de 30 minutos e resumo de ocupação.
- Persistência local em JSON versionado, com gravação atômica e limite de 1 MB. Novos snapshots preservam o próximo ID, mesmo após cancelamentos; arquivos antigos continuam legíveis e retomam a sequência a partir das reservas presentes. Ao carregar, arquivo ou pasta inexistente inicia uma agenda vazia; uma pasta no lugar do arquivo ou falta de acesso é erro de leitura, não uma agenda vazia. Descrições de recursos e nomes de responsáveis devem conter pelo menos uma letra, número, sinal de pontuação ou símbolo. Unicode incompleto, controles, separadores de linha/parágrafo e controles explícitos de direção são rejeitados antes de alterar a agenda ou carregar snapshots; acentos combinados, caracteres válidos de escrita e emojis com junção são preservados. Registros antigos com esses rótulos inválidos precisam ser corrigidos numa cópia antes da restauração; o original não é modificado. Campos desconhecidos ou repetidos são rejeitados ao carregar, inclusive dentro de recursos, reservas e cancelamentos, para evitar alterações silenciosas de metadados.

### Compatibilidade dos snapshots

A leitura aceita a versão 1 (sem recibos; cancelamentos antigos não podem ser reconstruídos) e a versão 2 (com a coleção `Cancelamentos` e o `ProximoId` obrigatório). O próximo salvamento grava a versão 2, sem alterar arquivos durante a leitura. O programa recusa recibos com identificadores repetidos, intervalos inválidos ou colisões com reservas ativas. Leitores antigos não aceitam a versão 2: preserve uma cópia original v1 se precisar continuar usando a versão anterior. O limite de 1 MB inclui o histórico; um salvamento acima desse limite falha antes de sobrescrever o arquivo.

A biblioteca destina-se a um consumidor local, com chamadas à agenda detalhada serializadas externamente. A substituição de snapshots é atômica, mas não protege de atualizações perdidas entre diferentes processos ou instâncias.

### Primeira vaga que comporta o grupo

`PrimeiroHorarioLivre(dia, duracao, deslocamentoFuso, participantes)` sugere
o primeiro horário de um recurso que comporte o grupo. Se duas opções
começarem juntas, o código do recurso desempata. A consulta retorna
código, início e fim (ou `null`) e não cria uma reserva. As sugestões só
incluem horários que terminam até 20h no deslocamento informado. Uma janela
representável no último dia do calendário pode ser consultada normalmente.
Se o grupo só puder se reunir a partir de uma hora local, passe um último
argumento `TimeOnly` no deslocamento da consulta. Por exemplo,
`PrimeiroHorarioLivre(dia, duracao, deslocamentoFuso, participantes, new TimeOnly(13, 15))`
busca opções a partir de 13h15, na grade existente de 30 minutos: a primeira
possível é 13h30. O limite é inclusivo; às 13h30, uma vaga às 13h30 vale.
Limite antes das 08h não muda a abertura. Se não couber até as 20h, retorna
`null`, sem avançar para outro dia.
Veja os [critérios de aceitação](docs/specs/primeira-vaga-por-capacidade.md).

Para comparar salas antes de reservar, `PrimeirosHorariosLivres(dia, duracao,
deslocamentoFuso, participantes, aPartirDe)` retorna a primeira vaga de cada
sala compatível na mesma grade. A lista é somente leitura e ordenada por
horário e código. Se nenhuma sala comportar o grupo ou a duração, retorna
uma lista vazia. O limite de horário local é opcional.

### Prévia de reagendamento sem cancelar a reserva

`AlternativasReagendamento(id, dia, deslocamentoFuso, aPartirDe)` usa a
duração e o tamanho do grupo da reserva ativa para listar uma primeira vaga
por recurso compatível. A consulta exclui somente o intervalo da própria
reserva dos conflitos, permitindo reaproveitar parte ou todo o horário
atual sem cancelar antes de decidir. Todas as outras reservas continuam
bloqueando suas vagas. A lista é ordenada por horário e código, não contém
responsáveis e não altera a agenda ou o snapshot. ID inexistente ou
cancelado é rejeitado. O limite local opcional segue a grade de 30 minutos.
A disponibilidade deve ser revalidada por `Reagendar` na confirmação; esta
consulta não reserva nem garante exclusividade. Disponível na biblioteca,
não como endpoint da API experimental.

### Resumo de ocupação no deslocamento da consulta

Use `Resumo(codigo, dia, deslocamentoFuso)` quando o consumidor já conhece o
deslocamento que define a janela de 08h a 20h. A consulta compara instantes
absolutos, recorta reservas na abertura e no fechamento e não altera a agenda.
`Resumo(codigo, dia)` mantém a regra antiga de agrupar pela data da reserva,
mesmo quando há deslocamentos misturados. Ambos os resumos somam as durações
antes de descartar a fração de minuto do total. Veja a
[especificação](docs/specs/resumo-por-deslocamento.md).

Para listar as reservas que ocupam essa mesma janela, use
`Consultar(dia, deslocamentoFuso, recurso: "sala-A")`. A consulta também
aceita o filtro `responsavel`. O resultado traz a reserva original inteira
(com seu horário e deslocamento de origem), mesmo que só uma parte dela
caia na janela. Reservas que apenas encostam na abertura ou no fechamento
não aparecem. A consulta antiga `Consultar(dia)` mantém seu agrupamento
pela data armazenada.

Em consultas por deslocamento, a janela local inteira de 08h a 20h precisa
caber no calendário UTC. Por exemplo, no último dia suportado, UTC−03:00
é válido, mas UTC−05:00 não, pois o fechamento cai no dia seguinte em UTC.
Nesse caso, a agenda rejeita o parâmetro `dia` sem alterar reservas.

## Tecnologias implementadas

.NET 8 e C# na biblioteca; API experimental ASP.NET Core, Entity Framework Core e PostgreSQL; interface React/TypeScript com Node.js 24 e Vite. Docker Compose é opção local, conforme [execução](docs/EXECUCAO.md).

## Escopo da primeira versão

- [x] Cadastrar recursos
- [x] Reservar períodos disponíveis
- [x] Cancelar e consultar reservas
- [x] Consultar as janelas livres de um recurso a partir de uma duração mínima

## Critérios para concluir a primeira versão

- [x] Implementar o fluxo principal com validação de entradas e tratamento de erros.
- [x] Documentar instalação, configuração e execução com comandos reproduzíveis.
- [x] Adicionar exemplos de uso e dados fictícios.
- [x] Verificar os casos principais e limites com o [guia de validação](docs/GUIA_DE_VALIDACAO.md) e os testes executáveis.

## Primeiro uso

Instale o **SDK .NET 8** (não apenas o runtime) e execute na raiz do clone.
O projeto é uma biblioteca: para experimentar o fluxo real, crie um
console temporário que referencia o código do repositório. Estes comandos
usam Bash e não alteram os arquivos versionados:

```bash
dotnet --list-sdks
demo="$(mktemp -d)"
dotnet new console --name ExemploReserva --framework net8.0 --output "$demo"
dotnet add "$demo/ExemploReserva.csproj" reference "$PWD/src/ReservaSalas/ReservaSalas.csproj"
```

Substitua o conteúdo de `Program.cs` nesse diretório temporário por:

```csharp
using ReservaSalas;

var agenda = new AgendaSalas();
agenda.CadastrarRecurso("sala-a", "Sala de estudo", 12);
var inicio = new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.FromHours(-3));
var reserva = agenda.Reservar("sala-a", "Responsável fictício", inicio, inicio.AddHours(1), 4);
Console.WriteLine($"Reserva {reserva.Id} em {reserva.CodigoRecurso}");
```

```bash
dotnet run --project "$demo/ExemploReserva.csproj"
```

A saída esperada é `Reserva 1 em sala-a`. O exemplo mantém os dados em
memória; salvar e recuperar um snapshot JSON é opcional, via
`ArquivoAgenda.Salvar(agenda, caminho)` e `ArquivoAgenda.Carregar(caminho)`.

## Desenvolvimento

Execute na raiz do repositório:

```bash
dotnet build src/ReservaSalas/ReservaSalas.csproj
dotnet run --project tests/ReservaSalas.Tests/ReservaSalas.Tests.csproj
```

O GitHub Actions executa a validação em pushes e pull requests, incluindo API com banco descartável, exercício de backup/restauração em outro banco descartável e build da interface com teste de isolamento de sessões no Chromium, a partir do candidato extraído. A persistência JSON é local e demonstrativa; não é banco multiusuário nem substitui uma API transacional.

## Privacidade e configuração

Usar dados fictícios nos exemplos e manter senhas, tokens, arquivos pessoais e credenciais fora do controle de versão. Os snapshots são JSON sem criptografia e as reservas ativas contêm o nome do responsável. Recibos não retêm esse nome nem o tamanho do grupo, mas códigos e horários também podem revelar informações sobre a organização. Restrinja o acesso ao arquivo e às cópias de segurança; não compartilhe dados reais.


## Licença

Ainda não definida.

## Documentação para manutenção

O [guia de validação](docs/GUIA_DE_VALIDACAO.md) contém testes de regressão, pontos críticos e critérios para revisar a próxima alteração.

## Código e roteiro de estudo

Como confirmaria que uma reserva restaurada do disco respeita as mesmas regras de uma reserva nova? O [guia de engenharia reversa](docs/ENGENHARIA_REVERSA.md) reúne o mapa dos módulos e uma pergunta técnica baseada no projeto.

Mantido por [João Junior](https://github.com/juniordev830).


Para transferir uma reserva detalhada com o grupo atualizado, use
`AgendaSalas.Reagendar(id, sala, inicio, fim, participantes)`. A agenda valida
sala, intervalo e participantes antes de aplicar a mudança, mantendo o ID e
o responsável. Os outros overloads mantêm a quantidade anterior. O arquivo
local só é atualizado ao chamar `ArquivoAgenda.Salvar`.

Use `ResumosDoDia(dia, deslocamentoFuso)` para consultar, por código, a ocupação e os minutos livres de todos os recursos, inclusive os sem reservas. A consulta é somente leitura e usa a mesma janela de 08h a 20h do resumo individual com fuso explícito.

## Candidato interno e recuperação

Use `ArquivoAgenda.Inspecionar(caminho)` para verificar um snapshot existente (v1/v2)
sem criar backup nem migrar o arquivo. O resultado `ResumoSnapshot` contém somente
as contagens de recursos, reservas ativas e cancelamentos, sem nomes, IDs ou horários.
Arquivo ausente é erro nessa operação, ao contrário de `Carregar`, que preserva
a inicialização de uma agenda vazia. A inspeção não valida permissões de escrita,
não reserva o arquivo para mudança futura e não substitui um backup independente.
Um snapshot v1 registra zero recibos porque esse formato não contém o histórico.
As contagens ainda podem revelar atividade e não devem ser divulgadas sem autorização.
Use somente arquivos regulares de dados em diretórios confiáveis. Em Linux, a
leitura rejeita tamanho zero antes da abertura (inclui FIFOs locais), evitando
bloqueio nessa condição. A verificação não classifica todo tipo especial
nem protege contra substituição concorrente do caminho.

Use `ArquivoAgenda.CriarBackup(origem, destino)` para copiar os bytes de um
snapshot v1/v2 válido sem migrar nem sobrescrever um destino existente.
Em POSIX, snapshots novos e backups são privados (modo 0600 sujeito à umask);
controle a ACL no Windows e as permissões de arquivos antigos. A leitura, a gravação e o backup recusam links simbólicos/pontos de reanálise no caminho final, inclusive links pendentes. Use diretórios privados e confiáveis: a inspeção de atributos não é atômica com abertura ou renomeação e não verifica aliases físicos ou ancestrais.
Veja o [guia do candidato 0.1.2](docs/CANDIDATO.md) para construir fontes
reproduzíveis, incluindo biblioteca, API, frontend e testes; o exemplo de consumidor mede apenas a biblioteca. A licença
autoral permanece indefinida; o pacote é somente para validação interna.

A API experimental usa um backup lógico independente: [guia de recuperação PostgreSQL](docs/EXECUCAO.md#backup-e-recuperação-postgresql-local). O utilitário POSIX cria arquivo privado e não altera o banco de origem nem sobrescreve cópias existentes. Restore somente em destino novo e descartável; a demonstração compara os registros e as sequências e confirma que o banco restaurado impede conflitos. A cópia contém identificadores de responsáveis e não é criptografada.
