using System.Buffers;
using System.Globalization;
using System.Text;

namespace ReservaSalas;

public sealed record RecursoInfo(string Codigo, string Descricao, int Capacidade)
{
    public static RecursoInfo Criar(string codigo, string descricao, int capacidade)
    {
        if (string.IsNullOrWhiteSpace(codigo) || codigo.Length > 40 ||
            !codigo.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_'))
            throw new ArgumentException("Código de recurso inválido.");
        if (string.IsNullOrWhiteSpace(descricao) || descricao.Trim().Length > 120 ||
            !TextoAgenda.RotuloLegivel(descricao))
            throw new ArgumentException("Descrição inválida.");
        if (capacidade is < 1 or > 500)
            throw new ArgumentOutOfRangeException(nameof(capacidade));
        return new RecursoInfo(codigo.Trim(), descricao.Trim(), capacidade);
    }
}

/// <summary>Validação textual compartilhada pela agenda e pelo cadastro de salas na API.</summary>
public static class TextoAgenda
{
    /// <summary>Exige conteúdo gráfico sem controles de linha ou direção explícita, preservando Unicode válido.</summary>
    public static bool RotuloLegivel(string? texto)
    {
        var restante = texto.AsSpan();
        bool grafico = false;
        while (!restante.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(restante, out var rune, out var lidos) != OperationStatus.Done)
                return false;
            var categoria = Rune.GetUnicodeCategory(rune);
            if (categoria is UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator ||
                rune.Value is 0x061C or 0x200E or 0x200F or >= 0x202A and <= 0x202E or >= 0x2066 and <= 0x2069)
                return false;
            grafico |= Rune.IsLetterOrDigit(rune) || Rune.IsNumber(rune) ||
                Rune.IsPunctuation(rune) || Rune.IsSymbol(rune);
            restante = restante[lidos..];
        }
        return grafico;
    }
}

public sealed record ReservaDetalhada(
    int Id, string CodigoRecurso, string Responsavel,
    DateTimeOffset Inicio, DateTimeOffset Fim, int Participantes)
{
    public TimeSpan Duracao => Fim - Inicio;
    public bool Conflita(DateTimeOffset inicio, DateTimeOffset fim) =>
        inicio < Fim && fim > Inicio;
}

/// <summary>Recibo mínimo de cancelamento, sem dados do responsável ou do grupo.</summary>
public sealed record CancelamentoReserva(
    int Id, string CodigoRecurso, DateTimeOffset Inicio, DateTimeOffset Fim);

public sealed record ResumoAgenda(
    string Recurso, DateOnly Dia, int Quantidade, int MinutosOcupados,
    int Capacidade, int MinutosDisponiveis);

public sealed record HorarioDisponivel(
    string CodigoRecurso, DateTimeOffset Inicio, DateTimeOffset Fim);

/// <summary>
/// Agenda de salas independente do núcleo legado ReservaService.
/// Todo horário é informado com deslocamento explícito (DateTimeOffset).
/// Mutação é aplicada somente após todas as validações terem passado.
/// </summary>
public sealed class AgendaSalas
{
    private readonly Dictionary<string, RecursoInfo> _recursos =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ReservaDetalhada> _reservas = [];
    private readonly List<CancelamentoReserva> _cancelamentos = [];
    private int _proximoId = 1;

    internal int ProximoId => _proximoId;

    public IReadOnlyList<RecursoInfo> Recursos() =>
        _recursos.Values.OrderBy(r => r.Codigo, StringComparer.OrdinalIgnoreCase).ToArray();

    public IReadOnlyList<ReservaDetalhada> Reservas() => _reservas
        .OrderBy(r => r.Inicio)
        .ThenBy(r => r.CodigoRecurso, StringComparer.OrdinalIgnoreCase)
        .ThenBy(r => r.Id)
        .ToArray();

    /// <summary>Histórico independente dos recursos existentes e das reservas ativas.</summary>
    public IReadOnlyList<CancelamentoReserva> Cancelamentos() =>
        _cancelamentos.OrderBy(c => c.Id).ToArray();

    public void CadastrarRecurso(string codigo, string descricao, int capacidade)
    {
        var recurso = RecursoInfo.Criar(codigo, descricao, capacidade);
        if (!_recursos.TryAdd(recurso.Codigo, recurso))
            throw new InvalidOperationException("Este código de recurso já está cadastrado.");
    }

    public RecursoInfo BuscarRecurso(string codigo) =>
        _recursos.GetValueOrDefault(codigo) ??
        throw new KeyNotFoundException("Recurso não cadastrado: " + codigo);

    public RecursoInfo AtualizarRecurso(string codigo, string descricao, int capacidade)
    {
        var atual = BuscarRecurso(codigo);
        var atualizado = RecursoInfo.Criar(atual.Codigo, descricao, capacidade);
        if (_reservas.Any(r =>
            r.CodigoRecurso.Equals(atual.Codigo, StringComparison.OrdinalIgnoreCase) &&
            r.Participantes > atualizado.Capacidade))
            throw new InvalidOperationException("A nova capacidade é menor que o grupo de uma reserva existente.");
        _recursos[atual.Codigo] = atualizado;
        return atualizado;
    }

    public bool RemoverRecurso(string codigo)
    {
        if (!_recursos.ContainsKey(codigo)) return false;
        if (_reservas.Any(r => r.CodigoRecurso.Equals(codigo, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Não é possível remover um recurso com reservas.");
        return _recursos.Remove(codigo);
    }

    private static void ValidarPeriodo(DateTimeOffset inicio, DateTimeOffset fim)
    {
        if (fim <= inicio)
            throw new ArgumentException("O término deve ser depois do início.");
        var duracao = fim - inicio;
        if (duracao < TimeSpan.FromMinutes(15) || duracao > TimeSpan.FromHours(12))
            throw new ArgumentOutOfRangeException(nameof(fim), "Duração: 15 minutos a 12 horas.");
        // Operação local: 08:00 a 20:00, sem atravessar a meia-noite.
        if (inicio.Offset != fim.Offset || inicio.Date != fim.Date ||
            inicio.TimeOfDay < TimeSpan.FromHours(8) ||
            fim.TimeOfDay > TimeSpan.FromHours(20))
            throw new ArgumentException("Reservas devem ficar no mesmo dia, entre 08:00 e 20:00, no mesmo fuso.");
    }

    private void ValidarReserva(
        string codigo, string responsavel, DateTimeOffset inicio,
        DateTimeOffset fim, int participantes, int? idExcluido = null)
    {
        var recurso = BuscarRecurso(codigo);
        if (string.IsNullOrWhiteSpace(responsavel) ||
            responsavel.Trim().Length > 100 ||
            !TextoAgenda.RotuloLegivel(responsavel))
            throw new ArgumentException("Responsável inválido.");
        if (participantes < 1 || participantes > recurso.Capacidade)
            throw new ArgumentOutOfRangeException(nameof(participantes),
                "Participantes excedem a capacidade do recurso.");
        ValidarPeriodo(inicio, fim);
        if (_reservas.Any(r =>
            r.Id != idExcluido &&
            r.CodigoRecurso.Equals(recurso.Codigo, StringComparison.OrdinalIgnoreCase) &&
            r.Conflita(inicio, fim)))
            throw new InvalidOperationException("Conflito de horário neste recurso.");
    }

    public ReservaDetalhada Reservar(
        string codigo, string responsavel, DateTimeOffset inicio,
        DateTimeOffset fim, int participantes)
    {
        ValidarReserva(codigo, responsavel, inicio, fim, participantes);
        if (_proximoId == int.MaxValue)
            throw new InvalidOperationException("A sequência de reservas atingiu seu limite.");
        var booking = new ReservaDetalhada(_proximoId, BuscarRecurso(codigo).Codigo,
            responsavel.Trim(), inicio, fim, participantes);
        _reservas.Add(booking);
        _proximoId++;
        return booking;
    }

    public ReservaDetalhada Reagendar(
        int id, DateTimeOffset novoInicio, DateTimeOffset novoFim) =>
        AplicarReagendamento(id, novoInicio, novoFim, null);

    /// <summary>Altera o recurso e o horário da reserva sem mudar seu ID.</summary>
    public ReservaDetalhada Reagendar(
        int id, string novoRecurso, DateTimeOffset novoInicio, DateTimeOffset novoFim)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(novoRecurso);
        return AplicarReagendamento(id, novoInicio, novoFim, novoRecurso);
    }

    /// <summary>Valida e altera o recurso, o intervalo e o tamanho do grupo de uma vez.</summary>
    public ReservaDetalhada Reagendar(
        int id, string novoRecurso, DateTimeOffset novoInicio, DateTimeOffset novoFim,
        int participantes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(novoRecurso);
        return AplicarReagendamento(id, novoInicio, novoFim, novoRecurso, participantes);
    }

    private ReservaDetalhada AplicarReagendamento(
        int id, DateTimeOffset novoInicio, DateTimeOffset novoFim, string? novoRecurso,
        int? participantes = null)
    {
        var index = _reservas.FindIndex(r => r.Id == id);
        if (index < 0)
            throw new KeyNotFoundException("Reserva não encontrada.");

        var atual = _reservas[index];
        var destino = BuscarRecurso(novoRecurso ?? atual.CodigoRecurso);
        int grupo = participantes ?? atual.Participantes;
        ValidarReserva(destino.Codigo, atual.Responsavel, novoInicio, novoFim, grupo, id);
        var atualizado = atual with
        {
            CodigoRecurso = destino.Codigo,
            Inicio = novoInicio,
            Fim = novoFim,
            Participantes = grupo,
        };
        _reservas[index] = atualizado;
        return atualizado;
    }

    public void Cancelar(int id)
    {
        var index = _reservas.FindIndex(r => r.Id == id);
        if (index < 0)
            throw new KeyNotFoundException("Reserva não encontrada: " + id);
        var reserva = _reservas[index];
        _cancelamentos.Add(new CancelamentoReserva(
            reserva.Id, reserva.CodigoRecurso, reserva.Inicio, reserva.Fim));
        _reservas.RemoveAt(index);
    }

    public IReadOnlyList<ReservaDetalhada> Consultar(
        DateOnly? dia = null, string? recurso = null, string? responsavel = null)
    {
        IEnumerable<ReservaDetalhada> resultado = Reservas();
        if (dia is not null)
            resultado = resultado.Where(r =>
                DateOnly.FromDateTime(r.Inicio.Date) == dia.Value);
        return FiltrarConsulta(resultado, recurso, responsavel);
    }

    /// <summary>Lista as reservas que cruzam a janela 08h–20h no deslocamento informado.</summary>
    public IReadOnlyList<ReservaDetalhada> Consultar(
        DateOnly dia, TimeSpan deslocamentoFuso, string? recurso = null, string? responsavel = null)
    {
        var (inicio, limite) = JanelaNoOffset(dia, deslocamentoFuso);
        return FiltrarConsulta(Reservas().Where(r => r.Conflita(inicio, limite)), recurso, responsavel);
    }

    private static IReadOnlyList<ReservaDetalhada> FiltrarConsulta(
        IEnumerable<ReservaDetalhada> resultado, string? recurso, string? responsavel)
    {
        if (!string.IsNullOrWhiteSpace(recurso))
            resultado = resultado.Where(r =>
                r.CodigoRecurso.Equals(recurso, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(responsavel))
            resultado = resultado.Where(r =>
                r.Responsavel.Contains(responsavel, StringComparison.OrdinalIgnoreCase));
        return resultado.ToArray();
    }

    public IReadOnlyList<DateTimeOffset> HorariosLivres(
        string codigo, DateOnly dia, TimeSpan duracao, TimeSpan deslocamentoFuso)
    {
        var recurso = BuscarRecurso(codigo);
        var (inicio, limite) = JanelaDeDisponibilidade(dia, duracao, deslocamentoFuso);
        return CalcularHorariosLivres(recurso.Codigo, inicio, limite, duracao).ToList();
    }

    /// <summary>Consulta a primeira vaga que comporta o grupo, sem reservar.</summary>
    public HorarioDisponivel? PrimeiroHorarioLivre(
        DateOnly dia, TimeSpan duracao, TimeSpan deslocamentoFuso, int participantes) =>
        PrimeiroHorarioLivre(dia, duracao, deslocamentoFuso, participantes, TimeOnly.MinValue);

    /// <summary>Consulta a primeira vaga a partir de uma hora local inclusiva, sem reservar.</summary>
    public HorarioDisponivel? PrimeiroHorarioLivre(
        DateOnly dia, TimeSpan duracao, TimeSpan deslocamentoFuso, int participantes, TimeOnly aPartirDe)
    {
        return PrimeirosPorRecurso(dia, duracao, deslocamentoFuso, participantes, aPartirDe)
            .MinBy(horario => horario.Inicio);
    }

    /// <summary>Consulta uma primeira vaga por recurso, ordenada por horário e código.</summary>
    public IReadOnlyList<HorarioDisponivel> PrimeirosHorariosLivres(
        DateOnly dia, TimeSpan duracao, TimeSpan deslocamentoFuso, int participantes,
        TimeOnly aPartirDe = default) =>
        Array.AsReadOnly(PrimeirosPorRecurso(dia, duracao, deslocamentoFuso, participantes, aPartirDe)
            .OrderBy(horario => horario.Inicio)
            .ToArray());

    /// <summary>Simula reagendamento, preservando a duração e o grupo atuais.</summary>
    public IReadOnlyList<HorarioDisponivel> AlternativasReagendamento(
        int id, DateOnly dia, TimeSpan deslocamentoFuso, TimeOnly aPartirDe = default)
    {
        var atual = _reservas.Find(r => r.Id == id)
            ?? throw new KeyNotFoundException("Reserva não encontrada.");
        return Array.AsReadOnly(PrimeirosPorRecurso(dia, atual.Duracao, deslocamentoFuso,
            atual.Participantes, aPartirDe, id)
            .OrderBy(horario => horario.Inicio)
            .ToArray());
    }

    private IEnumerable<HorarioDisponivel> PrimeirosPorRecurso(
        DateOnly dia, TimeSpan duracao, TimeSpan deslocamentoFuso, int participantes,
        TimeOnly aPartirDe, int? idExcluido = null)
    {
        if (participantes is < 1 or > 500)
            throw new ArgumentOutOfRangeException(nameof(participantes));
        var (inicio, limite) = JanelaDeDisponibilidade(dia, duracao, deslocamentoFuso);
        // Recursos já estão ordenados por código; a ordem é mantida nos empates.
        foreach (var recurso in Recursos())
        {
            if (recurso.Capacidade < participantes) continue;
            foreach (var hora in CalcularHorariosLivres(recurso.Codigo, inicio, limite, duracao, aPartirDe, idExcluido))
            {
                yield return new HorarioDisponivel(recurso.Codigo, hora, hora + duracao);
                break;
            }
        }
    }

    private static (DateTimeOffset Inicio, DateTimeOffset Limite) JanelaDeDisponibilidade(
        DateOnly dia, TimeSpan duracao, TimeSpan deslocamentoFuso)
    {
        if (duracao < TimeSpan.FromMinutes(15) || duracao > TimeSpan.FromHours(12))
            throw new ArgumentOutOfRangeException(nameof(duracao));
        return JanelaNoOffset(dia, deslocamentoFuso);
    }

    private static (DateTimeOffset Inicio, DateTimeOffset Limite) JanelaNoOffset(
        DateOnly dia, TimeSpan deslocamentoFuso)
    {
        if (deslocamentoFuso < TimeSpan.FromHours(-14) ||
            deslocamentoFuso > TimeSpan.FromHours(14) ||
            deslocamentoFuso.Ticks % TimeSpan.TicksPerMinute != 0)
            throw new ArgumentOutOfRangeException(nameof(deslocamentoFuso));
        var inicioLocal = dia.ToDateTime(new TimeOnly(8, 0));
        var limiteLocal = dia.ToDateTime(new TimeOnly(20, 0));
        if (inicioLocal.Ticks - deslocamentoFuso.Ticks < DateTime.MinValue.Ticks ||
            limiteLocal.Ticks - deslocamentoFuso.Ticks > DateTime.MaxValue.Ticks)
            throw new ArgumentOutOfRangeException(nameof(dia),
                "A janela de 08h a 20h deve caber no calendário UTC com o deslocamento informado.");

        return (new DateTimeOffset(inicioLocal, deslocamentoFuso),
            new DateTimeOffset(limiteLocal, deslocamentoFuso));
    }

    private IEnumerable<DateTimeOffset> CalcularHorariosLivres(
        string codigo, DateTimeOffset inicio, DateTimeOffset limite, TimeSpan duracao,
        TimeOnly aPartirDe = default, int? idExcluido = null)
    {
        // Compare durations before constructing instants outside the consultation window.
        var ultimoInicio = limite - inicio - duracao;
        var passo = TimeSpan.FromMinutes(30);
        for (var decorrido = TimeSpan.Zero; decorrido <= ultimoInicio; decorrido += passo)
        {
            var cursor = inicio + decorrido;
            if (TimeOnly.FromTimeSpan(cursor.TimeOfDay) < aPartirDe) continue;
            var fim = cursor + duracao;
            if (!_reservas.Any(r =>
                r.Id != idExcluido &&
                r.CodigoRecurso.Equals(codigo, StringComparison.OrdinalIgnoreCase) &&
                r.Conflita(cursor, fim)))
                yield return cursor;
        }
    }

    public ResumoAgenda Resumo(string codigo, DateOnly dia)
    {
        var recurso = BuscarRecurso(codigo);
        var marcadas = Consultar(dia, codigo);
        int minutos = (int)(marcadas.Sum(r => r.Duracao.Ticks) / TimeSpan.TicksPerMinute);
        return new ResumoAgenda(
            recurso.Codigo, dia, marcadas.Count, minutos,
            recurso.Capacidade, 12 * 60 - minutos);
    }

    /// <summary>Resume as interseções com a janela 08h–20h no deslocamento informado.</summary>
    public ResumoAgenda Resumo(string codigo, DateOnly dia, TimeSpan deslocamentoFuso)
    {
        var recurso = BuscarRecurso(codigo);
        var (inicio, limite) = JanelaNoOffset(dia, deslocamentoFuso);
        return ResumirJanela(recurso, dia, inicio, limite, _reservas);
    }

    /// <summary>Resume todos os recursos, mesmo sem reservas, por código.</summary>
    public IReadOnlyList<ResumoAgenda> ResumosDoDia(DateOnly dia, TimeSpan deslocamentoFuso)
    {
        var (inicio, limite) = JanelaNoOffset(dia, deslocamentoFuso);
        var porRecurso = _reservas.ToLookup(r => r.CodigoRecurso, StringComparer.OrdinalIgnoreCase);
        return Array.AsReadOnly(Recursos()
            .Select(r => ResumirJanela(r, dia, inicio, limite, porRecurso[r.Codigo]))
            .ToArray());
    }

    private static ResumoAgenda ResumirJanela(
        RecursoInfo recurso, DateOnly dia, DateTimeOffset inicio, DateTimeOffset limite,
        IEnumerable<ReservaDetalhada> reservas)
    {
        int quantidade = 0;
        long ticksOcupados = 0;
        foreach (var reserva in reservas)
        {
            if (!reserva.CodigoRecurso.Equals(recurso.Codigo, StringComparison.OrdinalIgnoreCase) ||
                !reserva.Conflita(inicio, limite))
                continue;
            var inicioOcupado = reserva.Inicio > inicio ? reserva.Inicio : inicio;
            var fimOcupado = reserva.Fim < limite ? reserva.Fim : limite;
            ticksOcupados += (fimOcupado - inicioOcupado).Ticks;
            quantidade++;
        }

        int minutos = (int)(ticksOcupados / TimeSpan.TicksPerMinute);
        return new ResumoAgenda(recurso.Codigo, dia, quantidade, minutos,
            recurso.Capacidade, (int)(limite - inicio).TotalMinutes - minutos);
    }

    // Used only by controlled local snapshot loader; retains original identifiers.
    public static AgendaSalas Restaurar(
        IEnumerable<RecursoInfo> recursos, IEnumerable<ReservaDetalhada> reservas) =>
        Restaurar(recursos, reservas, null);

    internal static AgendaSalas Restaurar(
        IEnumerable<RecursoInfo> recursos, IEnumerable<ReservaDetalhada> reservas,
        int? proximoId, IEnumerable<CancelamentoReserva>? cancelamentos = null)
    {
        var agenda = new AgendaSalas();
        foreach (var recurso in recursos)
            agenda.CadastrarRecurso(recurso.Codigo, recurso.Descricao, recurso.Capacidade);
        foreach (var r in reservas.OrderBy(x => x.Id))
        {
            if (r.Id < 1 || r.Id < agenda._proximoId)
                throw new InvalidDataException("Identificadores de reservas inválidos.");
            agenda.ValidarReserva(r.CodigoRecurso, r.Responsavel,
                r.Inicio, r.Fim, r.Participantes);
            var normalizado = r with {
                CodigoRecurso = agenda.BuscarRecurso(r.CodigoRecurso).Codigo,
                Responsavel = r.Responsavel.Trim(),
            };
            agenda._reservas.Add(normalizado);
            agenda._proximoId = checked(r.Id + 1);
        }
        var ids = agenda._reservas.Select(r => r.Id).ToHashSet();
        foreach (var cancelamento in cancelamentos ?? [])
        {
            if (cancelamento.Id < 1 || !ids.Add(cancelamento.Id))
                throw new InvalidDataException("Identificadores de cancelamentos inválidos.");
            // A sala pode ter sido removida ou sua capacidade alterada após o cancelamento.
            RecursoInfo.Criar(cancelamento.CodigoRecurso, "Histórico", 1);
            ValidarPeriodo(cancelamento.Inicio, cancelamento.Fim);
            agenda._cancelamentos.Add(cancelamento);
            agenda._proximoId = Math.Max(agenda._proximoId, checked(cancelamento.Id + 1));
        }
        if (proximoId is int proximo)
        {
            if (proximo < agenda._proximoId)
                throw new InvalidDataException("O próximo identificador de reserva é inválido.");
            agenda._proximoId = proximo;
        }
        return agenda;
    }
}
