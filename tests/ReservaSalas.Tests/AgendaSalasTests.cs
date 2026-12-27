using System.Text.Json;
using ReservaSalas;

public static class AgendaSalasTests
{
    private static int _checks;
    private static readonly TimeSpan Fuso = TimeSpan.FromHours(-3);
    private static readonly DateOnly Dia = new(2026, 11, 7);

    private static DateTimeOffset Hora(int hora, int minuto = 0) =>
        new(2026, 11, 7, hora, minuto, 0, Fuso);

    private static void Verificar(bool condicao, string mensagem)
    {
        _checks++;
        if (!condicao) throw new Exception("Falha: " + mensagem);
    }

    private static T DeveFalhar<T>(Action acao) where T : Exception
    {
        _checks++;
        try
        {
            acao();
        }
        catch (T error)
        {
            return error;
        }
        catch (Exception error)
        {
            throw new Exception("Era esperada " + typeof(T).Name +
                ", mas recebemos " + error.GetType().Name, error);
        }
        throw new Exception("Era esperada exceção " + typeof(T).Name);
    }

    private static AgendaSalas NovaAgenda()
    {
        var agenda = new AgendaSalas();
        agenda.CadastrarRecurso("sala-A", "Sala de reunião 1", 8);
        agenda.CadastrarRecurso("projetor", "Projetor de apresentação", 1);
        return agenda;
    }

    private static void ReagendamentoComGrupoAtualizado()
    {
        var agenda = NovaAgenda();
        agenda.CadastrarRecurso("sala-b", "Sala fictícia menor", 3);
        var anterior = agenda.Reservar("sala-A", "Responsável fictício", Hora(9), Hora(10), 6);
        var ocupada = agenda.Reservar("sala-b", "Outro fictício", Hora(11), Hora(12), 2);
        var pasta = Path.Combine(Path.GetTempPath(), "agenda-fixture-" + Guid.NewGuid());
        Directory.CreateDirectory(pasta);
        try
        {
            var caminho = Path.Combine(pasta, "agenda.json");
            ArquivoAgenda.Salvar(agenda, caminho);
            var bytesAnteriores = File.ReadAllBytes(caminho);
            DeveFalhar<ArgumentOutOfRangeException>(() =>
                agenda.Reagendar(anterior.Id, "sala-b", Hora(10), Hora(11), 4));
            DeveFalhar<ArgumentOutOfRangeException>(() =>
                agenda.Reagendar(anterior.Id, "sala-b", Hora(10), Hora(11), 0));
            DeveFalhar<InvalidOperationException>(() =>
                agenda.Reagendar(anterior.Id, "sala-b", Hora(11), Hora(12), 2));
            Verificar(agenda.Reservas().SequenceEqual(new[] { anterior, ocupada }),
                "transferências rejeitadas preservam ambas as reservas");
            Verificar(File.ReadAllBytes(caminho).SequenceEqual(bytesAnteriores),
                "transferências rejeitadas não gravam o arquivo");

            var alterada = agenda.Reagendar(anterior.Id, "SALA-B", Hora(10), Hora(11), 3);
            Verificar(alterada == anterior with {
                CodigoRecurso = "sala-b", Inicio = Hora(10), Fim = Hora(11), Participantes = 3
            }, "transferência mantém ID e responsável e valida apenas os campos finais");
            Verificar(agenda.Reagendar(anterior.Id, Hora(10), Hora(11)).Participantes == 3,
                "sobrecarga antiga preserva o novo tamanho do grupo");
            Verificar(File.ReadAllBytes(caminho).SequenceEqual(bytesAnteriores),
                "a mudança em memória não grava automaticamente");
            ArquivoAgenda.Salvar(agenda, caminho);
            Verificar(ArquivoAgenda.Carregar(caminho).Reservas().Contains(alterada),
                "arquivo recarrega a mesma reserva transferida");
        }
        finally { Directory.Delete(pasta, true); }
    }

    private static void AtualizacaoDeRecursoPreservaAsReservas()
    {
        var agenda = NovaAgenda();
        var anterior = agenda.BuscarRecurso("sala-A");
        var reserva = agenda.Reservar("sala-A", "Responsável fictício", Hora(9), Hora(10), 6);
        DeveFalhar<InvalidOperationException>(() => agenda.AtualizarRecurso("SALA-A", "Descrição nova", 5));
        DeveFalhar<KeyNotFoundException>(() => agenda.AtualizarRecurso("inexistente", "Descrição nova", 5));
        Verificar(agenda.BuscarRecurso("sala-A") == anterior, "a rejeição preserva todos os dados da sala");
        var atual = agenda.AtualizarRecurso("SALA-A", "Descrição nova", 6);
        Verificar(atual.Codigo == anterior.Codigo && atual.Descricao == "Descrição nova" &&
            atual.Capacidade == 6 && agenda.BuscarRecurso("sala-A") == atual,
            "a atualização preserva o código e aceita capacidade igual ao grupo existente");
        Verificar(agenda.Reservas().Single() == reserva, "a atualização não altera a reserva");
        DeveFalhar<ArgumentOutOfRangeException>(() => agenda.Reservar("sala-A", "Outro grupo", Hora(10), Hora(11), 7));
    }

    private static void CadastroDeRecursos()
    {
        var agenda = NovaAgenda();
        Verificar(agenda.Recursos().Count == 2, "dois recursos cadastrados");
        Verificar(agenda.BuscarRecurso("SALA-a").Capacidade == 8,
            "busca independente de maiúsculas");
        DeveFalhar<InvalidOperationException>(() =>
            agenda.CadastrarRecurso("SALA-A", "duplicada", 4));
        DeveFalhar<ArgumentException>(() =>
            agenda.CadastrarRecurso("espaço inválido", "Recurso", 4));
        DeveFalhar<ArgumentException>(() =>
            agenda.CadastrarRecurso("ok", "", 4));
        DeveFalhar<ArgumentOutOfRangeException>(() =>
            agenda.CadastrarRecurso("ok", "Sala", 0));
        DeveFalhar<KeyNotFoundException>(() => agenda.BuscarRecurso("desconhecido"));
        Verificar(agenda.RemoverRecurso("projetor"), "remoção do projetor livre");
        Verificar(!agenda.RemoverRecurso("projetor"), "remoção repetida é falsa");
    }

    private static void CriacaoEConflitos()
    {
        var agenda = NovaAgenda();
        var inicial = agenda.Reservar("Sala-A", "Ana", Hora(9), Hora(10), 4);
        Verificar(inicial.Id == 1, "primeiro identificador");
        Verificar(inicial.Duracao == TimeSpan.FromHours(1), "duração correta");

        DeveFalhar<InvalidOperationException>(() =>
            agenda.Reservar("sala-a", "Bruno", Hora(9, 30), Hora(10, 30), 2));
        var adjacente = agenda.Reservar("sala-a", "Bruno", Hora(10), Hora(11), 2);
        Verificar(adjacente.Id == 2, "rejeição de conflito não consome IDs");
        agenda.Reservar("projetor", "Carol", Hora(9), Hora(10), 1);
        Verificar(agenda.Reservas().Count == 3, "recursos diferentes coexistem");
        DeveFalhar<ArgumentOutOfRangeException>(() =>
            agenda.Reservar("sala-a", "Ana", Hora(12), Hora(13), 9));
        DeveFalhar<ArgumentException>(() =>
            agenda.Reservar("sala-a", "   ", Hora(12), Hora(13), 1));
        DeveFalhar<ArgumentOutOfRangeException>(() =>
            agenda.Reservar("sala-a", "Ana", Hora(12), Hora(12, 10), 2));
        DeveFalhar<ArgumentException>(() =>
            agenda.Reservar("sala-a", "Ana", Hora(7), Hora(9), 2));
        DeveFalhar<ArgumentException>(() =>
            agenda.Reservar("sala-a", "Ana", Hora(19), Hora(21), 2));
        DeveFalhar<ArgumentException>(() =>
            agenda.Reservar("sala-a", "Ana", Hora(12), Hora(11), 2));
    }

    private static void ReagendamentoAtomico()
    {
        var agenda = NovaAgenda();
        var primeira = agenda.Reservar("sala-A", "Ana", Hora(9), Hora(10), 2);
        agenda.Reservar("sala-A", "Bruno", Hora(10), Hora(11), 2);
        DeveFalhar<InvalidOperationException>(() =>
            agenda.Reagendar(primeira.Id, Hora(10, 30), Hora(11, 30)));
        Verificar(agenda.Reservas().First().Inicio == Hora(9),
            "conflito não altera a reserva original");
        var modificada = agenda.Reagendar(primeira.Id, Hora(11), Hora(12));
        Verificar(modificada.Id == primeira.Id, "reagendamento mantém ID");
        Verificar(modificada.Responsavel == "Ana", "responsável preservado");
        Verificar(agenda.Reservas().Count == 2, "não duplica na atualização");
        DeveFalhar<KeyNotFoundException>(() => agenda.Reagendar(999, Hora(12), Hora(13)));
        DeveFalhar<InvalidOperationException>(() => agenda.RemoverRecurso("sala-a"));
        agenda.Cancelar(primeira.Id);
        DeveFalhar<KeyNotFoundException>(() => agenda.Cancelar(primeira.Id));
        Verificar(agenda.Reservas().Count == 1, "cancelamento selecionado");
    }

    private static void ReagendamentoEntreRecursos()
    {
        var agenda = NovaAgenda();
        agenda.CadastrarRecurso("sala-B", "Sala de reunião 2", 6);
        var inicial = agenda.Reservar("sala-A", "Ana", Hora(9), Hora(10), 4);
        agenda.Reservar("sala-B", "Bia", Hora(9), Hora(10), 3);

        DeveFalhar<ArgumentOutOfRangeException>(() =>
            agenda.Reagendar(inicial.Id, "projetor", Hora(10), Hora(11)));
        DeveFalhar<InvalidOperationException>(() =>
            agenda.Reagendar(inicial.Id, "sala-B", Hora(9), Hora(10)));
        DeveFalhar<KeyNotFoundException>(() =>
            agenda.Reagendar(inicial.Id, "inexistente", Hora(10), Hora(11)));
        Verificar(agenda.Consultar(recurso: "sala-A").Single() == inicial,
            "falhas preservam a reserva original no recurso inicial");

        var movida = agenda.Reagendar(inicial.Id, "SALA-b", Hora(10), Hora(11));
        Verificar(movida == (inicial with { CodigoRecurso = "sala-B",
            Inicio = Hora(10), Fim = Hora(11) }),
            "transferência preserva identidade, responsável e participantes");
        Verificar(agenda.Consultar(recurso: "sala-A").Count == 0 &&
            agenda.Consultar(recurso: "sala-B").Count == 2,
            "mudança libera o recurso anterior sem duplicar a reserva");
        Verificar(agenda.HorariosLivres("sala-A", Dia, TimeSpan.FromHours(1), Fuso)
            .Contains(Hora(9)), "horário original disponível após transferência");

        var pasta = Directory.CreateTempSubdirectory("reserva-transferida-");
        try
        {
            var destino = Path.Combine(pasta.FullName, "agenda.json");
            ArquivoAgenda.Salvar(agenda, destino);
            var restaurada = ArquivoAgenda.Carregar(destino);
            Verificar(restaurada.Consultar(recurso: "sala-B").Last() == movida,
                "snapshot preserva o novo recurso da reserva");
            Verificar(restaurada.Reservar("sala-A", "Lia", Hora(9), Hora(10), 2).Id == 3,
                "transferência não consome um novo ID");
        }
        finally
        {
            pasta.Delete(recursive: true);
        }
    }

    private static void ConsultasEHorariosLivres()
    {
        var agenda = NovaAgenda();
        agenda.Reservar("sala-a", "Ana Silva", Hora(9), Hora(10), 3);
        agenda.Reservar("sala-a", "Bruno", Hora(13), Hora(14), 4);
        agenda.Reservar("projetor", "Ana Silva", Hora(9), Hora(10), 1);

        Verificar(agenda.Consultar(Dia).Count == 3, "consulta por dia");
        Verificar(agenda.Consultar(Dia, "SALA-A").Count == 2, "filtro por recurso");
        Verificar(agenda.Consultar(responsavel: "ANA").Count == 2,
            "busca de responsável sem case");
        Verificar(agenda.Consultar(new DateOnly(2026, 11, 8)).Count == 0,
            "dia sem reservas");
        var livres = agenda.HorariosLivres("sala-a", Dia,
            TimeSpan.FromHours(1), Fuso);
        Verificar(livres.Contains(Hora(8)), "08h é válido antes da primeira reserva");
        Verificar(!livres.Contains(Hora(9)), "09h está reservado");
        Verificar(!livres.Contains(Hora(9, 30)), "09h30 conflita com reserva");
        Verificar(livres.Contains(Hora(10)), "10h é adjacente");
        Verificar(!livres.Contains(Hora(13)), "13h está reservado");
        Verificar(livres.Contains(Hora(19)), "19h é último slot de uma hora");
        Verificar(!livres.Contains(Hora(19, 30)), "19h30 ultrapassa 20h");
        DeveFalhar<ArgumentOutOfRangeException>(() =>
            agenda.HorariosLivres("sala-a", Dia, TimeSpan.FromMinutes(10), Fuso));
        var resumo = agenda.Resumo("sala-a", Dia);
        Verificar(resumo.Quantidade == 2, "contagem de reservas");
        Verificar(resumo.MinutosOcupados == 120, "tempo ocupado");
        Verificar(resumo.MinutosDisponiveis == 600, "tempo disponível");
        Verificar(resumo.Capacidade == 8, "capacidade no resumo");
    }

    private static void DisponibilidadeNoUltimoDiaRepresentavel()
    {
        var agenda = NovaAgenda();
        var dia = DateOnly.MaxValue;
        var fuso = TimeSpan.FromMinutes(-225);
        var abertura = new DateTimeOffset(dia.ToDateTime(new TimeOnly(8, 0)), fuso);
        var fechamento = new DateTimeOffset(dia.ToDateTime(new TimeOnly(20, 0)), fuso);

        var livres = agenda.HorariosLivres("sala-a", dia, TimeSpan.FromHours(12), fuso);
        Verificar(livres.SequenceEqual(new[] { abertura }),
            "dia no limite do calendário aceita a janela completa");

        agenda.Reservar("sala-A", "Pessoa Exemplo", abertura, fechamento, 8);
        Verificar(agenda.HorariosLivres("sala-a", dia, TimeSpan.FromMinutes(30), fuso).Count == 0,
            "dia ocupado no limite do calendário não tem horários livres");
        Verificar(agenda.PrimeiroHorarioLivre(dia, TimeSpan.FromHours(12), fuso, 8) is null,
            "consulta sem vaga no limite do calendário termina sem erro");
    }

    private static void ResumoPreservaSegundosAteSomar()
    {
        var agenda = NovaAgenda();
        agenda.Reservar("sala-a", "Reserva fictícia A", Hora(9), Hora(9, 15).AddSeconds(45), 1);
        agenda.Reservar("sala-a", "Reserva fictícia B", Hora(10), Hora(10, 15).AddSeconds(30), 1);
        agenda.Reservar("projetor", "Outro recurso fictício", Hora(9), Hora(9, 45), 1);

        var esperado = new ResumoAgenda("sala-A", Dia, 2, 31, 8, 689);
        Verificar(agenda.Resumo("sala-a", Dia) == esperado,
            "resumo diário soma durações exatas e descarta somente a fração do total");
        Verificar(agenda.Resumo("sala-a", Dia, Fuso) == esperado,
            "resumos têm a mesma precisão com reservas inteiras no mesmo fuso");
    }

    private static void ConsultaPorDeslocamento()
    {
        var agenda = NovaAgenda();
        var antes = agenda.Reservar("sala-A", "Equipe fictícia",
            new(2026, 11, 7, 10, 0, 0, TimeSpan.Zero),
            new(2026, 11, 7, 11, 0, 0, TimeSpan.Zero), 2);
        var abertura = agenda.Reservar("sala-A", "Equipe fictícia",
            new(2026, 11, 7, 11, 0, 0, TimeSpan.Zero),
            new(2026, 11, 7, 12, 0, 0, TimeSpan.Zero), 2);
        var outroDia = agenda.Reservar("sala-A", "Equipe fictícia",
            new(2026, 11, 8, 8, 0, 0, TimeSpan.FromHours(14)),
            new(2026, 11, 8, 9, 0, 0, TimeSpan.FromHours(14)), 2);
        var depois = agenda.Reservar("sala-A", "Equipe fictícia",
            new(2026, 11, 7, 19, 0, 0, TimeSpan.FromHours(-4)),
            new(2026, 11, 7, 20, 0, 0, TimeSpan.FromHours(-4)), 2);
        var projetor = agenda.Reservar("projetor", "Outro grupo", Hora(9), Hora(10), 1);

        Verificar(agenda.Consultar(Dia).SequenceEqual(new[] { antes, abertura, projetor, depois }),
            "a consulta legada continua agrupando pela data armazenada");
        Verificar(agenda.Consultar(Dia, Fuso).SequenceEqual(new[] { abertura, projetor, outroDia }),
            "a janela exclui reservas adjacentes e aceita outra data armazenada");
        Verificar(agenda.Consultar(Dia, Fuso, "SALA-a", "FICTÍCIA").SequenceEqual(new[] { abertura, outroDia }),
            "a consulta no deslocamento preserva horário original, ordem e filtros");
        Verificar(agenda.Consultar(Dia, Fuso, responsavel: "Outro").SequenceEqual(new[] { projetor }),
            "o filtro de responsável pode ser usado sozinho");
        Verificar(agenda.Consultar(Dia.AddDays(2), Fuso).Count == 0, "dia livre devolve coleção vazia");
        DeveFalhar<ArgumentOutOfRangeException>(() => agenda.Consultar(Dia, TimeSpan.FromSeconds(1)));

        var caminho = Path.Combine(Path.GetTempPath(), "agenda-consulta-" + Guid.NewGuid() + ".json");
        try
        {
            ArquivoAgenda.Salvar(agenda, caminho);
            var original = File.ReadAllBytes(caminho);
            var reaberta = ArquivoAgenda.Carregar(caminho);
            Verificar(reaberta.Consultar(Dia, Fuso).SequenceEqual(new[] { abertura, projetor, outroDia }),
                "a consulta do arquivo reaberto mantém a seleção");
            Verificar(reaberta.Reservas().SequenceEqual(agenda.Reservas()) &&
                File.ReadAllBytes(caminho).SequenceEqual(original), "consultas não mudam memória ou arquivo");
        }
        finally { File.Delete(caminho); }
    }

    private static void ResumoPorDeslocamento()
    {
        var positivo = TimeSpan.FromHours(6);
        var negativo = TimeSpan.FromHours(-6);
        DateTimeOffset Local(DateOnly dia, TimeOnly hora, TimeSpan fuso) =>
            new(dia.ToDateTime(hora), fuso);
        var agenda = NovaAgenda();
        foreach (var fuso in new[] { positivo, negativo })
            agenda.Reservar("sala-a", "Reserva fictícia",
                Local(Dia, new TimeOnly(8, 0), fuso), Local(Dia, new TimeOnly(20, 0), fuso), 2);
        var legado = agenda.Resumo("sala-a", Dia);
        Verificar(legado == new ResumoAgenda("sala-A", Dia, 2, 1440, 8, -720),
            "sobrecarga anterior mantém a regra de agregação local e não escolhe um fuso");
        foreach (var fuso in new[] { positivo, negativo })
        {
            var resumo = agenda.Resumo("sala-a", Dia, fuso);
            Verificar(resumo == new ResumoAgenda("sala-A", Dia, 1, 720, 8, 0),
                "cada janela absoluta inclui apenas sua reserva adjacente");
            Verificar(agenda.HorariosLivres("sala-a", Dia, TimeSpan.FromMinutes(30), fuso).Count == 0,
                "ocupação integral coincide com a consulta de horários livres");
        }

        var cortes = NovaAgenda();
        var véspera = Dia.AddDays(-1);
        var fusoAbertura = TimeSpan.FromMinutes(-390);
        var fusoFechamento = TimeSpan.FromMinutes(-330);
        cortes.Reservar("sala-a", "Abertura fictícia",
            Local(véspera, new TimeOnly(19, 0), fusoAbertura),
            Local(véspera, new TimeOnly(19, 59, 30), fusoAbertura), 1);
        cortes.Reservar("sala-a", "Fechamento fictício",
            Local(Dia, new TimeOnly(8, 0, 30), fusoFechamento),
            Local(Dia, new TimeOnly(9, 0), fusoFechamento), 1);
        cortes.Reservar("projetor", "Outro recurso fictício",
            Local(Dia, new TimeOnly(9, 0), positivo),
            Local(Dia, new TimeOnly(10, 0), positivo), 1);

        var parcial = cortes.Resumo("SALA-a", Dia, positivo);
        Verificar(parcial == new ResumoAgenda("sala-A", Dia, 2, 59, 8, 661),
            "recorta 29m30s em cada ponta, inclusive reserva da véspera, e não soma outro recurso");
        var livres = cortes.HorariosLivres("sala-a", Dia, TimeSpan.FromMinutes(30), positivo);
        Verificar(livres.Count == 22 &&
            livres.First() == Local(Dia, new TimeOnly(8, 30), positivo) &&
            livres.Last() == Local(Dia, new TimeOnly(19, 0), positivo),
            "as mesmas pontas estão ocupadas no calendário de disponibilidade");
        Verificar(cortes.Resumo("sala-a", Dia.AddDays(2), positivo) ==
            new ResumoAgenda("sala-A", Dia.AddDays(2), 0, 0, 8, 720),
            "janela sem interseção fica totalmente disponível");
        DeveFalhar<ArgumentOutOfRangeException>(() =>
            cortes.Resumo("sala-a", Dia, TimeSpan.FromHours(15)));
        DeveFalhar<ArgumentOutOfRangeException>(() =>
            cortes.Resumo("sala-a", Dia, TimeSpan.FromSeconds(30)));
        DeveFalhar<KeyNotFoundException>(() => cortes.Resumo("desconhecida", Dia, positivo));
    }

    private static void PrimeiraVagaPorCapacidade()
    {
        var agenda = NovaAgenda();
        agenda.CadastrarRecurso("sala-B", "Sala ampla", 10);
        var duracao = TimeSpan.FromHours(1);
        Verificar(agenda.PrimeiroHorarioLivre(Dia, duracao, Fuso, 8)?.CodigoRecurso == "sala-A",
            "capacidade exata é suficiente e código desempata");
        agenda.Reservar("sala-A", "Pessoa fictícia", Hora(8), Hora(9), 8);

        var sugestao = agenda.PrimeiroHorarioLivre(Dia, duracao, Fuso, 8);
        Verificar(sugestao is not null && sugestao.CodigoRecurso == "sala-B" &&
            sugestao.Inicio == Hora(8) && sugestao.Fim == Hora(9),
            "retorna a opção elegível mais cedo e não inclui equipamento menor");
        Verificar(agenda.Reservas().Count == 1, "consulta não cria uma reserva");
        Verificar(agenda.PrimeiroHorarioLivre(Dia, duracao, Fuso, 11) is null,
            "sem capacidade suficiente não há sugestão");
        DeveFalhar<ArgumentOutOfRangeException>(() =>
            agenda.PrimeiroHorarioLivre(Dia, duracao, Fuso, 0));
        DeveFalhar<ArgumentOutOfRangeException>(() =>
            agenda.PrimeiroHorarioLivre(Dia, duracao, Fuso, 501));
        DeveFalhar<ArgumentOutOfRangeException>(() =>
            agenda.PrimeiroHorarioLivre(Dia, TimeSpan.Zero, Fuso, 50));
        DeveFalhar<ArgumentOutOfRangeException>(() =>
            agenda.PrimeiroHorarioLivre(Dia, duracao, TimeSpan.FromSeconds(30), 50));

        var pasta = Directory.CreateTempSubdirectory("primeira-vaga-");
        try
        {
            var caminho = Path.Combine(pasta.FullName, "agenda.json");
            ArquivoAgenda.Salvar(agenda, caminho);
            var antes = File.ReadAllBytes(caminho);
            var recarregada = ArquivoAgenda.Carregar(caminho);
            Verificar(recarregada.PrimeiroHorarioLivre(Dia, duracao, Fuso, 8) == sugestao,
                "a mesma consulta funciona no snapshot restaurado");
            Verificar(File.ReadAllBytes(caminho).SequenceEqual(antes),
                "consulta não altera o snapshot");
            recarregada.Reservar("sala-B", "Pessoa fictícia", Hora(8), Hora(20), 8);
            Verificar(recarregada.PrimeiroHorarioLivre(Dia, duracao, Fuso, 10) is null,
                "recurso elegível totalmente ocupado não gera sugestão");
        }
        finally
        {
            pasta.Delete(recursive: true);
        }
    }

    private static void PersistenciaLocal()
    {
        var pasta = Path.Combine(Path.GetTempPath(), "gx-agenda-" +
            Guid.NewGuid().ToString("N"));
        var destino = Path.Combine(pasta, "dados.json");
        try
        {
            var vazia = ArquivoAgenda.Carregar(destino);
            Verificar(vazia.Reservas().Count == 0, "arquivo novo é agenda vazia");
            var agenda = NovaAgenda();
            agenda.Reservar("sala-a", "Ana", Hora(9), Hora(10), 2);
            agenda.Reservar("projetor", "Carol", Hora(10), Hora(11), 1);
            ArquivoAgenda.Salvar(agenda, destino);
            Verificar(File.Exists(destino), "arquivo persistido");
            if (!OperatingSystem.IsWindows())
                Verificar((File.GetUnixFileMode(destino) & (UnixFileMode.GroupRead | UnixFileMode.OtherRead |
                    UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) == 0, "snapshot novo privado em POSIX");
            var recarregada = ArquivoAgenda.Carregar(destino);
            Verificar(recarregada.Recursos().Count == 2, "recursos persistidos");
            Verificar(recarregada.Reservas().Count == 2, "reservas persistidas");
            Verificar(recarregada.Reservas()[0].Responsavel == "Ana",
                "responsável persistido");
            Verificar(recarregada.Reservar("sala-a", "Davi", Hora(11), Hora(12), 2).Id == 3,
                "sequência restaurada sem colisões de ID");

            // An incomplete Unicode pair must not enter state and be silently changed on save.
            foreach (var invalido in new[] { "Nome \uD83D", "\uDC00 nome" })
            {
                DeveFalhar<ArgumentException>(() =>
                    agenda.CadastrarRecurso("sala-b", invalido, 8));
                DeveFalhar<ArgumentException>(() =>
                    agenda.Reservar("sala-a", invalido, Hora(10), Hora(11), 2));
            }
            Verificar(agenda.Recursos().Count == 2 && agenda.Reservas().Count == 2,
                "Unicode inválido não altera recursos nem reservas");
            agenda.CadastrarRecurso("sala-b", "Sala fictícia \U0001F4CB", 4);
            var comUnicode = agenda.Reservar("sala-b", "Pessoa fictícia \U0001F680", Hora(10), Hora(11), 2);
            Verificar(comUnicode.Id == 3, "responsável inválido não consome identificadores");
            ArquivoAgenda.Salvar(agenda, destino);
            var unicodeReaberto = ArquivoAgenda.Carregar(destino);
            Verificar(unicodeReaberto.BuscarRecurso("sala-b").Descricao == "Sala fictícia \U0001F4CB" &&
                unicodeReaberto.Reservas().Contains(comUnicode),
                "caracteres suplementares válidos sobrevivem ao snapshot");

            // Invalid JSON must not be mistaken for an empty agenda.
            foreach (var (json, campo) in new[]
            {
                ("""{"Versao":1,"Recursos":[null],"Reservas":[]}""", "Recurso"),
                ("""{"Versao":1,"Recursos":[],"Reservas":[null]}""", "Reserva"),
            })
            {
                File.WriteAllText(destino, json);
                var erro = DeveFalhar<InvalidDataException>(() => ArquivoAgenda.Carregar(destino));
                Verificar(erro.Message.Contains(campo) && erro.Message.Contains("posição 1"),
                    "item nulo identifica a coleção e a posição");
                Verificar(File.ReadAllText(destino) == json, "backup inválido não é alterado");
            }
            const string backupComMetadados = """
                {"Versao":1,"Recursos":[],"Reservas":[],"Metadados":{"Origem":"fixture"}}
                """;
            File.WriteAllText(destino, backupComMetadados);
            DeveFalhar<InvalidDataException>(() => ArquivoAgenda.Carregar(destino));
            Verificar(File.ReadAllText(destino) == backupComMetadados,
                "arquivo com campo raiz desconhecido permanece intacto");
            foreach (var json in new[]
            {
                """{"Versao":1,"Recursos":[{"Codigo":"sala","Descricao":"Sala fictícia","Capacidade":4,"Equipamentos":[]}],"Reservas":[]}""",
                """{"Versao":1,"Recursos":[{"Codigo":"sala","Descricao":"Sala fictícia","Capacidade":4}],"Reservas":[{"Id":1,"CodigoRecurso":"sala","Responsavel":"Pessoa fictícia","Inicio":"2026-11-07T09:00:00-03:00","Fim":"2026-11-07T10:00:00-03:00","Participantes":2,"Observacao":"Fixture"}]}""",
            })
            {
                File.WriteAllText(destino, json);
                DeveFalhar<InvalidDataException>(() => ArquivoAgenda.Carregar(destino));
                Verificar(File.ReadAllText(destino) == json,
                    "backup com metadados de recurso ou reserva permanece intacto");
            }
            File.WriteAllText(destino, "{INVALIDO");
            DeveFalhar<InvalidDataException>(() => ArquivoAgenda.Carregar(destino));
            File.WriteAllText(destino, "{\"Versao\":2,\"Recursos\":[],\"Reservas\":[]}");
            DeveFalhar<InvalidDataException>(() => ArquivoAgenda.Carregar(destino));

            File.WriteAllBytes(destino, new byte[] { 0xC3, 0x28 });
            DeveFalhar<InvalidDataException>(() => ArquivoAgenda.Carregar(destino));

            File.WriteAllBytes(destino, new byte[1_000_001]);
            DeveFalhar<InvalidDataException>(() => ArquivoAgenda.Carregar(destino));
        }
        finally
        {
            if (Directory.Exists(pasta)) Directory.Delete(pasta, recursive: true);
        }
    }

    private static void PersistenciaNaoConfundeFalhaComAusencia()
    {
        var pasta = Directory.CreateTempSubdirectory("gx-agenda-leitura-");
        try
        {
            var ausente = Path.Combine(pasta.FullName, "agenda.json");
            var aindaNaoCriada = ArquivoAgenda.Carregar(ausente);
            Verificar(aindaNaoCriada.Reservas().Count == 0 &&
                !File.Exists(ausente), "arquivo ausente representa agenda nova, sem gravar");

            var marcador = Path.Combine(pasta.FullName, "preservar.txt");
            File.WriteAllText(marcador, "arquivo fictício");
            DeveFalhar<UnauthorizedAccessException>(() => ArquivoAgenda.Carregar(pasta.FullName));
            Verificar(File.ReadAllText(marcador) == "arquivo fictício",
                "o erro de leitura não altera os arquivos da pasta");
        }
        finally
        {
            pasta.Delete(recursive: true);
        }
    }

    private static void PersistenciaPreservaIdsCancelados()
    {
        var pasta = Directory.CreateTempSubdirectory("gx-agenda-ids-");
        var destino = Path.Combine(pasta.FullName, "agenda.json");
        try
        {
            var agenda = NovaAgenda();
            var primeira = agenda.Reservar("sala-a", "Ana", Hora(9), Hora(10), 2);
            var ultima = agenda.Reservar("sala-a", "Bia", Hora(10), Hora(11), 2);
            agenda.Cancelar(ultima.Id);
            ArquivoAgenda.Salvar(agenda, destino);

            var carregada = ArquivoAgenda.Carregar(destino);
            var seguinte = carregada.Reservar("sala-a", "Caio", Hora(10), Hora(11), 2);
            Verificar(seguinte.Id == 3, "após recarregar, não reutiliza ID cancelado");
            carregada.Cancelar(primeira.Id);
            carregada.Cancelar(seguinte.Id);
            ArquivoAgenda.Salvar(carregada, destino);
            var vazia = ArquivoAgenda.Carregar(destino);
            Verificar(vazia.Reservar("sala-a", "Davi", Hora(10), Hora(11), 2).Id == 4,
                "sequência é mantida também quando a agenda fica vazia");

            File.WriteAllText(destino, """
                {"Versao":1,"Recursos":[{"Codigo":"sala-a","Descricao":"Sala","Capacidade":8}],"Reservas":[]}
                """);
            var legado = ArquivoAgenda.Carregar(destino);
            Verificar(legado.Reservar("sala-a", "Lia", Hora(9), Hora(10), 1).Id == 1,
                "snapshots anteriores sem Próximo ID continuam legíveis");

            ArquivoAgenda.Salvar(legado, destino);
            var invalido = File.ReadAllText(destino).Replace("\"ProximoId\": 2", "\"ProximoId\": 1");
            File.WriteAllText(destino, invalido);
            DeveFalhar<InvalidDataException>(() => ArquivoAgenda.Carregar(destino));
        }
        finally
        {
            pasta.Delete(recursive: true);
        }
    }

    private static void PrimeiraVagaAPartirDeHoraLocal()
    {
        var agenda = NovaAgenda();
        agenda.CadastrarRecurso("sala-B", "Segunda sala fictícia", 8);
        agenda.CadastrarRecurso("sala-C", "Terceira sala fictícia", 8);
        var duracao = TimeSpan.FromHours(1);
        var fimDaManha = new TimeOnly(13, 15);

        Verificar(agenda.PrimeiroHorarioLivre(Dia, duracao, Fuso, 8, fimDaManha) ==
            new HorarioDisponivel("sala-A", Hora(13, 30), Hora(14, 30)),
            "13h15 usa a próxima opção da grade, com desempate por código");
        var ocupada = agenda.Reservar("sala-A", "Pessoa fictícia",
            Hora(13, 30), Hora(14), 8);
        Verificar(agenda.PrimeiroHorarioLivre(Dia, duracao, Fuso, 8, new TimeOnly(13, 30)) ==
            new HorarioDisponivel("sala-B", Hora(13, 30), Hora(14, 30)),
            "limite inclusivo, capacidade do grupo e conflito respeitados");
        Verificar(agenda.PrimeiroHorarioLivre(Dia, duracao, Fuso, 8, new TimeOnly(7, 45)) ==
            agenda.PrimeiroHorarioLivre(Dia, duracao, Fuso, 8),
            "limite anterior à abertura equivale à consulta original");
        Verificar(agenda.PrimeiroHorarioLivre(Dia, duracao, Fuso, 8, new TimeOnly(19, 0)) ==
            new HorarioDisponivel("sala-A", Hora(19), Hora(20)),
            "última opção pode terminar exatamente no fechamento");
        Verificar(agenda.PrimeiroHorarioLivre(Dia, duracao, Fuso, 8, new TimeOnly(19, 1)) is null,
            "nenhuma opção se a próxima posição não comportar a duração");
        Verificar(agenda.PrimeiroHorarioLivre(Dia, duracao, Fuso, 8, new TimeOnly(20, 15)) is null,
            "limite após fechamento não transfere a busca para outro dia");
        Verificar(agenda.Reservas().SequenceEqual(new[] { ocupada }),
            "a consulta com limite não altera as reservas existentes");
    }

    private static void AlternativasDeHorarioPorSala()
    {
        var agenda = NovaAgenda();
        agenda.CadastrarRecurso("sala-C", "Terceira sala fictícia", 8);
        agenda.CadastrarRecurso("sala-B", "Segunda sala fictícia", 8);
        var reserva = agenda.Reservar("sala-A", "Pessoa fictícia", Hora(13, 30), Hora(15), 8);
        var duracao = TimeSpan.FromHours(1);
        var alternativas = agenda.PrimeirosHorariosLivres(Dia, duracao, Fuso, 8, new TimeOnly(13, 15));

        Verificar(alternativas.SequenceEqual(new[]
        {
            new HorarioDisponivel("sala-B", Hora(13, 30), Hora(14, 30)),
            new HorarioDisponivel("sala-C", Hora(13, 30), Hora(14, 30)),
            new HorarioDisponivel("sala-A", Hora(15), Hora(16)),
        }), "oferece uma primeira vaga por sala, ordenada por horário e código");
        Verificar(agenda.PrimeiroHorarioLivre(Dia, duracao, Fuso, 8, new TimeOnly(13, 15)) == alternativas[0],
            "consulta original e alternativas têm a mesma primeira opção");
        Verificar(agenda.PrimeirosHorariosLivres(Dia, duracao, Fuso, 8, new TimeOnly(19, 1)).Count == 0,
            "não oferece vagas que ultrapassam o expediente");
        Verificar(agenda.PrimeirosHorariosLivres(Dia, duracao, Fuso, 9).Count == 0,
            "nenhuma sala comporta o grupo maior");
        var lista = (IList<HorarioDisponivel>)alternativas;
        DeveFalhar<NotSupportedException>(() => lista.Clear());
        Verificar(agenda.Reservas().SequenceEqual(new[] { reserva }), "consulta não altera a agenda");
    }

    private static void ResumoDeTodosOsRecursos()
    {
        var agenda = NovaAgenda();
        agenda.CadastrarRecurso("sala-C", "Sala fictícia", 4);
        var reserva = agenda.Reservar("sala-A", "Responsável fictício", Hora(13, 30), Hora(15), 2);
        var retrato = agenda.ResumosDoDia(Dia, Fuso);
        Verificar(retrato.SequenceEqual(agenda.Recursos().Select(r => agenda.Resumo(r.Codigo, Dia, Fuso))),
            "resumos individuais e em lote coincidem, incluindo recursos sem reservas");
        DeveFalhar<NotSupportedException>(() => ((IList<ResumoAgenda>)retrato).Clear());
        agenda.Cancelar(reserva.Id);
        Verificar(!retrato.SequenceEqual(agenda.ResumosDoDia(Dia, Fuso)),
            "cancelamento atualiza a próxima consulta sem alterar o retrato anterior");
        Verificar(new AgendaSalas().ResumosDoDia(Dia, Fuso).Count == 0,
            "agenda sem recursos tem resumo vazio");
    }

    private static void JanelaForaDoCalendarioUtc()
    {
        var agenda = NovaAgenda();
        var deslocamentoInicial = TimeSpan.FromHours(9);
        var deslocamentoFinal = TimeSpan.FromHours(-5);
        var falhaInicio = DeveFalhar<ArgumentOutOfRangeException>(() =>
            agenda.ResumosDoDia(DateOnly.MinValue, deslocamentoInicial));
        var falhaFim = DeveFalhar<ArgumentOutOfRangeException>(() =>
            agenda.HorariosLivres("sala-A", DateOnly.MaxValue, TimeSpan.FromMinutes(30),
                deslocamentoFinal));
        Verificar(falhaInicio.ParamName == "dia" && falhaFim.ParamName == "dia",
            "datas incompatíveis com o deslocamento identificam o parâmetro dia");
        Verificar(agenda.ResumosDoDia(DateOnly.MinValue, TimeSpan.FromHours(8)).Count == 2,
            "abertura exatamente no primeiro instante UTC é válida");
        Verificar(agenda.ResumosDoDia(DateOnly.MaxValue, TimeSpan.FromHours(-3)).Count == 2,
            "último dia com fechamento às 23h UTC é válido");
        Verificar(agenda.Reservas().Count == 0, "consulta não modifica a agenda");
    }


    private static void HistoricoCancelamentosPersistido()
    {
        var pasta = Directory.CreateTempSubdirectory("gx-agenda-cancelamentos-");
        var destino = Path.Combine(pasta.FullName, "agenda.json");
        try
        {
            var agenda = NovaAgenda();
            const string privado = "RESPONSAVEL_CANCELADO_FICTICIO";
            var cancelada = agenda.Reservar("sala-a", privado, Hora(9), Hora(10), 2);
            agenda.Cancelar(cancelada.Id);
            var nova = agenda.Reservar("sala-a", "Pessoa fictícia", Hora(9), Hora(10), 2);
            Verificar(nova.Id != cancelada.Id && agenda.Reservas().Count == 1,
                "cancelamento libera período e mantém apenas reserva ativa");
            ArquivoAgenda.Salvar(agenda, destino);
            var texto = File.ReadAllText(destino);
            using var json = System.Text.Json.JsonDocument.Parse(texto);
            Verificar(json.RootElement.TryGetProperty("Cancelamentos", out var historico) &&
                historico.GetArrayLength() == 1 &&
                historico[0].GetProperty("Id").GetInt32() == cancelada.Id,
                "snapshot preserva histórico do cancelamento conforme regra de domínio");
            Verificar(!texto.Contains(privado, StringComparison.Ordinal),
                "histórico não retém o nome do responsável cancelado");
            Verificar(json.RootElement.GetProperty("Versao").GetInt32() == 2 &&
                !historico[0].TryGetProperty("Responsavel", out _) &&
                !historico[0].TryGetProperty("Participantes", out _),
                "schema v2 explícito e recibo sem responsável nem tamanho do grupo");

            var reaberta = ArquivoAgenda.Carregar(destino);
            var recibo = new CancelamentoReserva(cancelada.Id, cancelada.CodigoRecurso, Hora(9), Hora(10));
            Verificar(reaberta.Cancelamentos().SequenceEqual(new[] { recibo }) &&
                reaberta.Reservas().SequenceEqual(new[] { nova }),
                "recibo completo e reserva ativa são restaurados separadamente");
            var consulta = reaberta.Cancelamentos();
            DeveFalhar<KeyNotFoundException>(() => reaberta.Cancelar(cancelada.Id));
            Verificar(reaberta.Cancelamentos().Count == 1,
                "cancelamento repetido não duplica histórico");
            reaberta.Cancelar(nova.Id);
            Verificar(consulta.Count == 1 && reaberta.Cancelamentos().Count == 2,
                "consulta concluída não muda com cancelamento posterior");
            Verificar(reaberta.RemoverRecurso("sala-a"), "histórico não impede remover sala sem reservas ativas");
            ArquivoAgenda.Salvar(reaberta, destino);
            var semSala = ArquivoAgenda.Carregar(destino);
            Verificar(semSala.Reservas().Count == 0 && semSala.Cancelamentos().Count == 2 &&
                semSala.Cancelamentos()[0] == recibo, "recibo sobrevive à remoção do recurso");
            semSala.CadastrarRecurso("sala-a", "Sala fictícia reaberta", 3);
            Verificar(semSala.Reservar("sala-a", "Pessoa fictícia", Hora(9), Hora(10), 2).Id == 3,
                "recibos não bloqueiam a reserva e sequência continua sem colisão");

            // Versão 1 não contém recibos; o programa não inventa cancelamentos anteriores.
            const string legado = """{"Versao":1,"Recursos":[],"Reservas":[],"ProximoId":7}""";
            File.WriteAllText(destino, legado);
            var antigo = ArquivoAgenda.Carregar(destino);
            Verificar(antigo.Cancelamentos().Count == 0,
                "v1 permanece legível com histórico inicialmente vazio");
            antigo.CadastrarRecurso("sala-b", "Sala fictícia", 4);
            Verificar(antigo.Reservar("sala-b", "Pessoa fictícia", Hora(9), Hora(10), 2).Id == 7,
                "v1 mantém próximo ID mesmo sem histórico");

            const string item =
                """{"Id":1,"CodigoRecurso":"sala-a","Inicio":"2026-11-07T09:00:00-03:00","Fim":"2026-11-07T10:00:00-03:00"}""";
            foreach (var invalido in new[]
            {
                """{"Versao":2,"Recursos":[],"Reservas":[],"ProximoId":2}""",
                """{"Versao":2,"Recursos":[],"Reservas":[],"Cancelamentos":[]}""",
                """{"Versao":2,"Recursos":[],"Reservas":[],"ProximoId":2,"Cancelamentos":[null]}""",
                $$"""{"Versao":1,"Recursos":[],"Reservas":[],"ProximoId":2,"Cancelamentos":[{{item}}]}""",
                $$"""{"Versao":2,"Recursos":[],"Reservas":[],"ProximoId":2,"Cancelamentos":[{{item}},{{item}}]}""",
                $$"""{"Versao":2,"Recursos":[],"Reservas":[],"ProximoId":1,"Cancelamentos":[{{item}}]}""",
                $$"""{"Versao":2,"Recursos":[],"Reservas":[],"ProximoId":2,"Cancelamentos":[{{item.Replace("\"Id\":1", "\"Id\":0")}}]}""",
                $$"""{"Versao":2,"Recursos":[],"Reservas":[],"ProximoId":2,"Cancelamentos":[{{item.Replace("10:00:00", "09:00:00")}}]}""",
                $$"""{"Versao":2,"Recursos":[],"Reservas":[],"ProximoId":2,"Cancelamentos":[{{item.Replace("sala-a", "código inválido")}}]}""",
                $$"""{"Versao":2,"Recursos":[],"Reservas":[],"ProximoId":2,"Cancelamentos":[{{item.Replace("}", ""","Responsavel":"fixture"}""")}}]}""",
                texto.Replace("\"Cancelamentos\": [", "\"Cancelamentos\": [], \"Cancelamentos\": ["),
                texto.Replace("\"Id\": 1", "\"Id\": 2"),
                texto.Replace("\"Id\": 1", "\"Id\": 9, \"I\\u0064\": 1"),
            })
            {
                File.WriteAllText(destino, invalido);
                DeveFalhar<InvalidDataException>(() => ArquivoAgenda.Carregar(destino));
                Verificar(File.ReadAllText(destino) == invalido,
                    "snapshot com histórico inválido não é alterado");
            }
            ArquivoAgenda.Salvar(semSala, destino);
            var antes = File.ReadAllBytes(destino);
            var grande = NovaAgenda();
            for (int i = 0; i < 10000; i++)
            {
                var reserva = grande.Reservar("sala-a", "Pessoa fictícia", Hora(9), Hora(10), 1);
                grande.Cancelar(reserva.Id);
            }
            DeveFalhar<InvalidDataException>(() => ArquivoAgenda.Salvar(grande, destino));
            Verificar(File.ReadAllBytes(destino).SequenceEqual(antes) &&
                Directory.GetFiles(pasta.FullName, ".agenda-*.tmp").Length == 0,
                "histórico acima de 1 MB preserva snapshot anterior e não deixa temporários");
        }
        finally
        {
            pasta.Delete(recursive: true);
        }
    }

    private static void BackupValidadoEExclusivo()
    {
        var pasta = Directory.CreateTempSubdirectory("gx-agenda-backup-");
        try
        {
            var origem = Path.Combine(pasta.FullName, "origem.json");
            var backup = Path.Combine(pasta.FullName, "backup.json");
            var agenda = NovaAgenda();
            agenda.Cancelar(agenda.Reservar("sala-a", "Pessoa fictícia", Hora(9), Hora(10), 2).Id);
            ArquivoAgenda.Salvar(agenda, origem);
            var antes = File.ReadAllBytes(origem);
            ArquivoAgenda.CriarBackup(origem, backup);
            Verificar(File.ReadAllBytes(backup).SequenceEqual(antes), "backup conserva bytes exatos");
            Verificar(File.ReadAllBytes(origem).SequenceEqual(antes), "backup não modifica fonte");
            Verificar(ArquivoAgenda.Carregar(backup).Cancelamentos().Count == 1, "recuperação de histórico");
            if (!OperatingSystem.IsWindows())
                Verificar((File.GetUnixFileMode(backup) & (UnixFileMode.GroupRead | UnixFileMode.OtherRead)) == 0,
                    "backup não é legível por grupo/outros");
            DeveFalhar<IOException>(() => ArquivoAgenda.CriarBackup(origem, backup));
            DeveFalhar<IOException>(() => ArquivoAgenda.CriarBackup(origem, origem));
            Verificar(File.ReadAllBytes(backup).SequenceEqual(antes), "backup não sobrescreve destino");
            Verificar(File.ReadAllBytes(origem).SequenceEqual(antes), "origem não sobrescrita");
            var legado = Path.Combine(pasta.FullName, "legado.json");
            var copia = Path.Combine(pasta.FullName, "copia-v1.json");
            File.WriteAllText(legado, """{"Versao":1,"Recursos":[],"Reservas":[]}""");
            ArquivoAgenda.CriarBackup(legado, copia);
            Verificar(File.ReadAllBytes(legado).SequenceEqual(File.ReadAllBytes(copia)), "backup v1 sem migração");
            File.WriteAllText(origem, "{INVALIDO");
            var ausente = Path.Combine(pasta.FullName, "ausente.json");
            DeveFalhar<InvalidDataException>(() => ArquivoAgenda.CriarBackup(origem, ausente));
            DeveFalhar<FileNotFoundException>(() => ArquivoAgenda.CriarBackup(ausente, origem));
            Verificar(!File.Exists(ausente) && File.ReadAllText(origem) == "{INVALIDO", "erro não publica backup");
            Verificar(!Directory.GetFiles(pasta.FullName, "*.tmp").Any(), "temporários removidos");
        }
        finally { pasta.Delete(recursive: true); }
    }

    private static void InspecaoEstritaDeSnapshot()
    {
        var pasta = Directory.CreateTempSubdirectory("gx-agenda-inspecao-");
        try
        {
            var caminho = Path.Combine(pasta.FullName, "agenda.json");
            var ausente = Path.Combine(pasta.FullName, "ausente.json");
            var agenda = NovaAgenda();
            agenda.Reservar("sala-a", "Pessoa fictícia", Hora(9), Hora(10), 2);
            agenda.Cancelar(agenda.Reservar("sala-a", "Pessoa fictícia", Hora(10), Hora(11), 2).Id);
            ArquivoAgenda.Salvar(agenda, caminho);
            var antes = File.ReadAllBytes(caminho);
            var arquivos = Directory.GetFiles(pasta.FullName);
            Verificar(ArquivoAgenda.Inspecionar(caminho) == new ResumoSnapshot(2, 1, 1),
                "inspeção devolve apenas contagens de recursos, reservas e recibos");
            Verificar(File.ReadAllBytes(caminho).SequenceEqual(antes) &&
                Directory.GetFiles(pasta.FullName).SequenceEqual(arquivos),
                "inspeção não altera bytes nem cria arquivos");
            DeveFalhar<FileNotFoundException>(() => ArquivoAgenda.Inspecionar(ausente));
            Verificar(ArquivoAgenda.Carregar(ausente).Recursos().Count == 0,
                "carregamento legado ainda inicializa agenda vazia");
            File.WriteAllText(caminho, """{"Versao":1,"Recursos":[],"Reservas":[]}""");
            antes = File.ReadAllBytes(caminho);
            Verificar(ArquivoAgenda.Inspecionar(caminho) == new ResumoSnapshot(0, 0, 0),
                "inspeção aceita v1 vazio sem migrá-lo");
            Verificar(File.ReadAllBytes(caminho).SequenceEqual(antes), "v1 permanece intacto");
            File.WriteAllText(caminho, "{INVALIDO");
            DeveFalhar<InvalidDataException>(() => ArquivoAgenda.Inspecionar(caminho));
            Verificar(File.ReadAllText(caminho) == "{INVALIDO" && !File.Exists(ausente),
                "erro preserva origem e não cria destino");
            if (!OperatingSystem.IsWindows())
            {
                var link = Path.Combine(pasta.FullName, "link.json");
                File.CreateSymbolicLink(link, caminho);
                DeveFalhar<IOException>(() => ArquivoAgenda.Inspecionar(link));
                Verificar(new FileInfo(link).LinkTarget == caminho, "inspeção preserva link rejeitado");
            }
        }
        finally { pasta.Delete(recursive: true); }
    }

    private static void PersistenciaRecusaFifoLinux()
    {
        if (!OperatingSystem.IsLinux()) return;
        var pasta = Directory.CreateTempSubdirectory("gx-agenda-fifo-");
        try
        {
            var caminho = Path.Combine(pasta.FullName, "entrada.fifo");
            var fifo = new System.Diagnostics.ProcessStartInfo("mkfifo") { UseShellExecute = false };
            fifo.ArgumentList.Add(caminho);
            using (var criador = System.Diagnostics.Process.Start(fifo)!)
            {
                if (!criador.WaitForExit(3000))
                {
                    criador.Kill();
                    criador.WaitForExit();
                    throw new Exception("mkfifo excedeu o limite de tempo.");
                }
                Verificar(criador.ExitCode == 0, "fixture FIFO criada");
            }
            var comando = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = false
            };
            if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet")
                comando.ArgumentList.Add(typeof(AgendaSalasTests).Assembly.Location);
            comando.ArgumentList.Add("--probe-fifo");
            comando.ArgumentList.Add(caminho);
            using var processo = System.Diagnostics.Process.Start(comando)!;
            if (!processo.WaitForExit(5000))
            {
                processo.Kill(entireProcessTree: true);
                processo.WaitForExit();
                throw new Exception("Leitura do FIFO bloqueou o processo.");
            }
            Verificar(processo.ExitCode == 0, "inspeção, carga e backup recusam FIFO sem bloquear");
            Verificar(!File.Exists(caminho + ".backup"), "FIFO recusado sem publicar backup");
            var vazio = Path.Combine(pasta.FullName, "vazio.json");
            File.WriteAllBytes(vazio, []);
            DeveFalhar<InvalidDataException>(() => ArquivoAgenda.Inspecionar(vazio));
        }
        finally { pasta.Delete(recursive: true); }
    }

    private static void PersistenciaRecusaLinksSimbolicos()
    {
        if (OperatingSystem.IsWindows()) return; // Fixture POSIX sem privilégio especial.
        var pasta = Directory.CreateTempSubdirectory("gx-agenda-links-");
        try
        {
            var agenda = NovaAgenda();
            var origem = Path.Combine(pasta.FullName, "origem.json");
            var ausente = Path.Combine(pasta.FullName, "ausente.json");
            var copia = Path.Combine(pasta.FullName, "copia.json");
            ArquivoAgenda.Salvar(agenda, origem);
            var antes = File.ReadAllBytes(origem);
            foreach (var alvo in new[] { origem, ausente })
            {
                var link = Path.Combine(pasta.FullName, "link.json");
                File.CreateSymbolicLink(link, alvo);
                DeveFalhar<IOException>(() => ArquivoAgenda.Carregar(link));
                DeveFalhar<IOException>(() => ArquivoAgenda.CriarBackup(link, copia));
                DeveFalhar<IOException>(() => ArquivoAgenda.Salvar(agenda, link));
                DeveFalhar<IOException>(() => ArquivoAgenda.CriarBackup(origem, link));
                Verificar(new FileInfo(link).LinkTarget == alvo, "link permanece intacto");
                Verificar(File.ReadAllBytes(origem).SequenceEqual(antes) &&
                    !File.Exists(ausente) && !File.Exists(copia), "origem e destinos preservados");
                File.Delete(link);
            }
            Verificar(!Directory.GetFiles(pasta.FullName, "*.tmp").Any(), "sem temporários residuais");
        }
        finally { pasta.Delete(recursive: true); }
    }

    private static void AlternativasDeReagendamento()
    {
        var agenda = NovaAgenda();
        agenda.CadastrarRecurso("sala-b", "Sala fictícia", 6);
        var original = agenda.Reservar("sala-A", "Pessoa fictícia", Hora(9), Hora(10), 5);
        var outra = agenda.Reservar("sala-A", "Grupo fictício", Hora(10), Hora(11), 4);
        agenda.Reservar("sala-b", "Grupo fictício", Hora(9), Hora(10), 4);
        var antes = agenda.Reservas().ToArray();
        var sugestoes = agenda.AlternativasReagendamento(original.Id, Dia, Fuso, new TimeOnly(9, 30));
        Verificar(sugestoes.SequenceEqual(new[] {
            new HorarioDisponivel("sala-b", Hora(10), Hora(11)),
            new HorarioDisponivel("sala-A", Hora(11), Hora(12))
        }), "alternativas respeitam o outro compromisso, duração, grupo e ordenação");
        var sobreposta = agenda.AlternativasReagendamento(original.Id, Dia, Fuso, new TimeOnly(8, 30));
        Verificar(sobreposta.First() == new HorarioDisponivel("sala-A", Hora(8, 30), Hora(9, 30)),
            "prévia pode reutilizar parte do próprio horário");
        Verificar(agenda.Reservas().SequenceEqual(antes), "consulta preserva todas as reservas");
        DeveFalhar<NotSupportedException>(() => ((IList<HorarioDisponivel>)sugestoes).Clear());
        DeveFalhar<KeyNotFoundException>(() => agenda.AlternativasReagendamento(999, Dia, Fuso));
        DeveFalhar<ArgumentOutOfRangeException>(() =>
            agenda.AlternativasReagendamento(original.Id, Dia, TimeSpan.FromHours(15)));
        agenda.Cancelar(original.Id);
        DeveFalhar<KeyNotFoundException>(() => agenda.AlternativasReagendamento(original.Id, Dia, Fuso));
        Verificar(agenda.Reservas().Contains(outra), "outra reserva permanece intacta");
    }

    private static void RotulosLegiveis()
    {
        var agenda = NovaAgenda();
        var antes = agenda.Recursos().ToArray();
        foreach (var invalido in new[] { "\u200B", "\u0301", "Sala\nA", "Sala\u202EABC", "Sala\u2028A", "\u0000A" })
        {
            DeveFalhar<ArgumentException>(() => agenda.CadastrarRecurso("nova", invalido, 2));
            DeveFalhar<ArgumentException>(() => agenda.AtualizarRecurso("sala-A", invalido, 8));
            DeveFalhar<ArgumentException>(() => agenda.Reservar("sala-A", invalido, Hora(9), Hora(10), 2));
        }
        Verificar(agenda.Recursos().SequenceEqual(antes) && agenda.Reservas().Count == 0,
            "rótulos rejeitados preservam recursos e reservas");
        agenda.CadastrarRecurso("nova", "Sala Cafe\u0301 👩\u200D💻", 2);
        var reserva = agenda.Reservar("nova", "Pessoa fictícia 👩\u200D💻", Hora(9), Hora(10), 2);
        Verificar(reserva.Id == 1, "rótulos rejeitados não consomem IDs");
        var pasta = Path.Combine(Path.GetTempPath(), "agenda-rotulos-" + Guid.NewGuid());
        Directory.CreateDirectory(pasta);
        try
        {
            var caminho = Path.Combine(pasta, "agenda.json");
            ArquivoAgenda.Salvar(agenda, caminho);
            var lida = ArquivoAgenda.Carregar(caminho);
            Verificar(lida.Recursos().SequenceEqual(agenda.Recursos()) && lida.Reservas().SequenceEqual(agenda.Reservas()),
                "acentos compostos e emojis com junção preservados");
            // A malformed preexisting snapshot is rejected without rewriting it.
            var invalido = """{"Versao":1,"Recursos":[{"Codigo":"sala","Descricao":"\u200B","Capacidade":2}],"Reservas":[]}""";
            File.WriteAllText(caminho, invalido);
            DeveFalhar<InvalidDataException>(() => ArquivoAgenda.Carregar(caminho));
            DeveFalhar<InvalidDataException>(() => ArquivoAgenda.Inspecionar(caminho));
            Verificar(File.ReadAllText(caminho) == invalido, "snapshot inválido preservado byte a byte");
        }
        finally { Directory.Delete(pasta, true); }
    }

    public static void Executar()
    {
        JanelaForaDoCalendarioUtc();
        CadastroDeRecursos();
        RotulosLegiveis();
        AtualizacaoDeRecursoPreservaAsReservas();
        ReagendamentoComGrupoAtualizado();
        CriacaoEConflitos();
        ReagendamentoAtomico();
        ReagendamentoEntreRecursos();
        ConsultasEHorariosLivres();
        DisponibilidadeNoUltimoDiaRepresentavel();
        ConsultaPorDeslocamento();
        ResumoPorDeslocamento();
        ResumoDeTodosOsRecursos();
        ResumoPreservaSegundosAteSomar();
        PrimeiraVagaPorCapacidade();
        PrimeiraVagaAPartirDeHoraLocal();
        AlternativasDeHorarioPorSala();
        AlternativasDeReagendamento();
        PersistenciaLocal();
        BackupValidadoEExclusivo();
        InspecaoEstritaDeSnapshot();
        PersistenciaRecusaFifoLinux();
        PersistenciaRecusaLinksSimbolicos();
        PersistenciaPreservaIdsCancelados();
        HistoricoCancelamentosPersistido();
        PersistenciaNaoConfundeFalhaComAusencia();
        Console.WriteLine($"AgendaSalas: {_checks} verificações aprovadas.");
    }
}
