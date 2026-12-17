# Reserva Salas

**Navegação** · [Estado atual](#estado-atual) · [Funcionalidades da agenda detalhada](#funcionalidades-da-agenda-detalhada) · [Tecnologias implementadas](#tecnologias-implementadas) · [Primeiro uso](#primeiro-uso) · [Código e estudo](docs/ENGENHARIA_REVERSA.md)

Reserva de salas e equipamentos com controle de conflitos, agenda diária, consulta de disponibilidade e persistência local em JSON.

## Estado atual

Aplicação de domínio em C# / .NET 8. O núcleo legado mantém reservas em memória com prevenção de conflitos e cancelamento. O módulo `AgendaSalas` adiciona cadastro de recursos, agenda com horários, reagendamento, consulta de disponibilidade e snapshots JSON locais. Ainda não há API ou interface integrada.

### Mapa de arquitetura

```mermaid
flowchart TD
    subgraph entrada["Uso da biblioteca .NET 8"]
        cliente("Aplicação C# consumidora<br/>chamadas aos serviços")
    end
    subgraph regras["Núcleos independentes"]
        legado("Reservas simples e conflitos<br/>Domain.cs · ReservaService")
        agenda("Recursos, vagas e reagendamento<br/>AgendaSalas.cs · AgendaSalas")
    end
    subgraph disco["Persistência local opcional"]
        arquivo("Leitura e gravação validadas<br/>ArquivoAgenda.cs")
        json("Snapshot versionado<br/>arquivo JSON local")
    end
    cliente -->|cria e cancela reservas simples| legado
    cliente -->|cadastro e consulta detalhada| agenda
    cliente -.->|salva ou abre agenda sob pedido| arquivo
    arquivo <-->|exporta e restaura estado| agenda
    arquivo <-->|lê e grava snapshot| json

    classDef ui fill:#DCECFB,stroke:#587B9A,color:#172C42
    classDef domain fill:#DDF2E6,stroke:#498467,color:#193B2C
    classDef disk fill:#FBE8D7,stroke:#A07146,color:#462D1A
    class cliente ui
    class legado,agenda domain
    class arquivo,json disk
    style entrada fill:#F0F7FD,stroke:#587B9A,color:#172C42,rx:12,ry:12
    style regras fill:#EFF8F2,stroke:#498467,color:#193B2C,rx:12,ry:12
    style disco fill:#FFF4E8,stroke:#A07146,color:#462D1A,rx:12,ry:12
```

No código: [núcleo legado](src/ReservaSalas/Domain.cs),
[agenda detalhada](src/ReservaSalas/AgendaSalas.cs) e
[snapshots locais](src/ReservaSalas/ArquivoAgenda.cs).
A persistência em JSON é usada pela agenda detalhada, não pelo núcleo legado.

## Funcionalidades da agenda detalhada

- Recursos com código, descrição e capacidade (1 a 500 pessoas). Use `AtualizarRecurso(codigo, descricao, capacidade)` para corrigir a descrição ou ajustar a lotação sem recadastrar a sala. O código e as reservas não mudam; reduzir a lotação abaixo do tamanho de um grupo já reservado é rejeitado sem alterar a sala.
- Reservas com `DateTimeOffset`, entre 08h e 20h, com duração de 15 minutos a 12 horas.
- Prevenção de conflitos, reagendamento atômico, cancelamento e filtros.
- A agenda detalhada move uma reserva para outro recurso via `Reagendar(id, novoRecurso, inicio, fim)`. O ID, o responsável e os participantes são preservados. Se o destino estiver ocupado ou não tiver capacidade suficiente, a reserva original permanece intacta.
- Consulta de horários livres em intervalos de 30 minutos e resumo de ocupação.
- Persistência local em JSON versionado, com gravação atômica e limite de 1 MB. Novos snapshots preservam o próximo ID, mesmo após cancelamentos; arquivos antigos continuam legíveis e retomam a sequência a partir das reservas presentes. Ao carregar, arquivo ou pasta inexistente inicia uma agenda vazia; uma pasta no lugar do arquivo ou falta de acesso é erro de leitura, não uma agenda vazia. Descrições de recursos e nomes de responsáveis com caracteres Unicode incompletos são rejeitados antes de alterar a agenda; acentos e emojis válidos são preservados no JSON. Campos desconhecidos na raiz ou dentro de recursos e reservas são rejeitados ao carregar, para evitar a perda silenciosa de metadados em uma gravação posterior.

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

.NET 8 e C#.

## Escopo da primeira versão

- [x] Cadastrar recursos
- [x] Reservar períodos disponíveis
- [x] Cancelar e consultar reservas
- [x] Consultar as janelas livres de um recurso a partir de uma duração mínima

## Critérios para concluir a primeira versão

- [ ] Implementar o fluxo principal com validação de entradas e tratamento de erros.
- [ ] Documentar instalação, configuração e execução com comandos reproduzíveis.
- [ ] Adicionar exemplos de uso e dados fictícios.
- [ ] Verificar os casos principais e limites e registrar os resultados.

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

O GitHub Actions executa a validação em pushes e pull requests. A persistência JSON é local e demonstrativa; não é banco multiusuário nem substitui uma API transacional.

## Privacidade e configuração

Usar dados fictícios nos exemplos e manter senhas, tokens, arquivos pessoais e credenciais fora do controle de versão.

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
