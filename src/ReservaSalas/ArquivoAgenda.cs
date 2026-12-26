using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReservaSalas;

/// <summary>Aggregate counts from a validated local snapshot, without individual records.</summary>
public sealed record ResumoSnapshot(int Recursos, int ReservasAtivas, int Cancelamentos);

/// <summary>
/// Persist agenda snapshots in a single local JSON document.
/// An atomic replace reduces the chance of a partial file after interruption.
/// For local demos only: this is not an encrypted, multiuser database.
/// </summary>
public static class ArquivoAgenda
{
    private const int LimiteBytes = 1_000_000;
    private sealed record Documento(
        int Versao, RecursoInfo[] Recursos, ReservaDetalhada[] Reservas, int? ProximoId = null,
        CancelamentoReserva[]? Cancelamentos = null);

    private static readonly JsonSerializerOptions Opcoes = new()
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true,
    };

    public static AgendaSalas Carregar(string caminho)
    {
        ValidarCaminho(caminho);
        try
        {
            return Desserializar(LerLimitado(caminho));
        }
        catch (FileNotFoundException)
        {
            return new AgendaSalas();
        }
        catch (DirectoryNotFoundException)
        {
            return new AgendaSalas();
        }
    }

    /// <summary>
    /// Validate an existing snapshot and return counts without writing or migrating it.
    /// Missing files are errors, unlike Carregar's empty-agenda initialization.
    /// </summary>
    public static ResumoSnapshot Inspecionar(string caminho)
    {
        ValidarCaminho(caminho);
        var agenda = Desserializar(LerLimitado(caminho));
        return new ResumoSnapshot(agenda.Recursos().Count, agenda.Reservas().Count,
            agenda.Cancelamentos().Count);
    }

    private static AgendaSalas Desserializar(byte[] bytes)
    {
        Documento? documento;
        try
        {
            using var json = JsonDocument.Parse(bytes);
            ValidarChavesUnicas(json.RootElement);
            documento = JsonSerializer.Deserialize<Documento>(bytes, Opcoes);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException("O arquivo contém JSON inválido ou incompatível com o formato da agenda.");
        }
        if (documento is null || documento.Versao is not (1 or 2) ||
            documento.Recursos is null || documento.Reservas is null ||
            (documento.Versao == 1 && documento.Cancelamentos is not null) ||
            (documento.Versao == 2 && (documento.Cancelamentos is null || documento.ProximoId is null)))
            throw new InvalidDataException("Versão ou estrutura inválida.");
        int recursoInvalido = Array.FindIndex(documento.Recursos, item => item is null);
        if (recursoInvalido >= 0)
            throw new InvalidDataException($"Recurso inválido na posição {recursoInvalido + 1}.");
        int reservaInvalida = Array.FindIndex(documento.Reservas, item => item is null);
        if (reservaInvalida >= 0)
            throw new InvalidDataException($"Reserva inválida na posição {reservaInvalida + 1}.");
        if (documento.Cancelamentos is not null)
        {
            int cancelamentoInvalido = Array.FindIndex(documento.Cancelamentos, item => item is null);
            if (cancelamentoInvalido >= 0)
                throw new InvalidDataException($"Cancelamento inválido na posição {cancelamentoInvalido + 1}.");
        }
        try
        {
            return AgendaSalas.Restaurar(documento.Recursos, documento.Reservas,
                documento.ProximoId, documento.Cancelamentos);
        }
        catch (Exception error) when (
            error is ArgumentException or InvalidOperationException
            or KeyNotFoundException or OverflowException)
        {
            throw new InvalidDataException("O arquivo contém recursos, reservas ou cancelamentos inválidos.");
        }
    }

    private static void ValidarChavesUnicas(JsonElement elemento)
    {
        // Evita que o desserializador aceite a última ocorrência em silêncio.
        if (elemento.ValueKind == JsonValueKind.Object)
        {
            var chaves = new HashSet<string>(StringComparer.Ordinal);
            foreach (var propriedade in elemento.EnumerateObject())
            {
                if (!chaves.Add(propriedade.Name))
                    throw new InvalidDataException("O arquivo contém campos JSON repetidos.");
                ValidarChavesUnicas(propriedade.Value);
            }
        }
        else if (elemento.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in elemento.EnumerateArray())
                ValidarChavesUnicas(item);
        }
    }

    private static byte[] LerLimitado(string caminho)
    {
        RecusarLinkFinal(caminho);
        // A valid JSON snapshot is never empty. On Linux, a FIFO reports
        // zero length even when data is queued; reject it before a blocking
        // open. This is not a general special-file or race-proof check.
        if (OperatingSystem.IsLinux() &&
            (File.GetAttributes(caminho) & FileAttributes.Directory) == 0 &&
            new FileInfo(caminho).Length == 0)
            throw new InvalidDataException("O snapshot está vazio ou não é um arquivo regular de dados.");
        using var arquivo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var buffer = new MemoryStream();
        var bloco = new byte[8192];
        while (true)
        {
            var lidos = arquivo.Read(bloco, 0, bloco.Length);
            if (lidos == 0) break;
            if (buffer.Length + lidos > LimiteBytes)
                throw new InvalidDataException("O arquivo ultrapassa 1 MB.");
            buffer.Write(bloco, 0, lidos);
        }
        return buffer.ToArray();
    }

    public static void Salvar(AgendaSalas agenda, string caminho)
    {
        ArgumentNullException.ThrowIfNull(agenda);
        ValidarCaminho(caminho);
        var documento = new Documento(2,
            agenda.Recursos().ToArray(), agenda.Reservas().ToArray(), agenda.ProximoId,
            agenda.Cancelamentos().ToArray());
        var bytes = JsonSerializer.SerializeToUtf8Bytes(documento, Opcoes);
        if (bytes.Length > LimiteBytes)
            throw new InvalidDataException("O arquivo ultrapassa 1 MB.");

        GravarAtomicamente(bytes, caminho, substituir: true);
    }

    /// <summary>Copy the exact validated snapshot without replacing an existing destination.</summary>
    public static void CriarBackup(string origem, string destino)
    {
        ValidarCaminho(origem);
        ValidarCaminho(destino);
        var bytes = LerLimitado(origem);
        _ = Desserializar(bytes);
        GravarAtomicamente(bytes, destino, substituir: false);
    }

    private static void GravarAtomicamente(byte[] bytes, string caminho, bool substituir)
    {
        caminho = Path.GetFullPath(caminho);
        RecusarLinkFinal(caminho);
        var pasta = Path.GetDirectoryName(caminho)!;
        Directory.CreateDirectory(pasta);
        var temporario = Path.Combine(pasta,
            ".agenda-" + Guid.NewGuid().ToString("N") + ".tmp");
        var criado = false;
        try
        {
            var opcoes = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
            };
            if (!OperatingSystem.IsWindows())
                opcoes.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var arquivo = new FileStream(temporario, opcoes))
            {
                criado = true;
                arquivo.Write(bytes);
                arquivo.Flush(flushToDisk: true);
            }
            RecusarLinkFinal(caminho);
            File.Move(temporario, caminho, overwrite: substituir);
        }
        finally
        {
            if (criado && File.Exists(temporario)) File.Delete(temporario);
        }
    }

    public static string CaminhoPadrao()
    {
        var customizado = Environment.GetEnvironmentVariable("GX_AGENDA_FILE");
        if (!string.IsNullOrWhiteSpace(customizado)) return customizado;
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".gx-reserva-salas", "agenda.json");
    }

    // A path attribute check is not atomic with open or rename. All callers
    // must keep the parent directory private and under their control.
    private static void RecusarLinkFinal(string caminho)
    {
        try
        {
            if ((File.GetAttributes(caminho) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Links simbólicos e pontos de reanálise não são aceitos.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    private static void ValidarCaminho(string caminho)
    {
        if (string.IsNullOrWhiteSpace(caminho))
            throw new ArgumentException("O caminho não pode ser vazio.", nameof(caminho));
    }
}
