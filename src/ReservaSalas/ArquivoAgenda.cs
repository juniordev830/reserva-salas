using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReservaSalas;

/// <summary>
/// Persist agenda snapshots in a single local JSON document.
/// An atomic replace reduces the chance of a partial file after interruption.
/// For local demos only: this is not an encrypted, multiuser database.
/// </summary>
public static class ArquivoAgenda
{
    private const int LimiteBytes = 1_000_000;
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record Documento(
        int Versao, RecursoInfo[] Recursos, ReservaDetalhada[] Reservas, int? ProximoId = null);

    private static readonly JsonSerializerOptions Opcoes = new()
    {
        PropertyNameCaseInsensitive = false,
        WriteIndented = true,
    };

    public static AgendaSalas Carregar(string caminho)
    {
        ValidarCaminho(caminho);
        Documento? documento;
        try
        {
            documento = JsonSerializer.Deserialize<Documento>(LerLimitado(caminho), Opcoes);
        }
        catch (FileNotFoundException)
        {
            return new AgendaSalas();
        }
        catch (DirectoryNotFoundException)
        {
            return new AgendaSalas();
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("O arquivo contém JSON inválido ou incompatível com o formato da agenda.", error);
        }
        if (documento is null || documento.Versao != 1 ||
            documento.Recursos is null || documento.Reservas is null)
            throw new InvalidDataException("Versão ou estrutura inválida.");
        int recursoInvalido = Array.FindIndex(documento.Recursos, item => item is null);
        if (recursoInvalido >= 0)
            throw new InvalidDataException($"Recurso inválido na posição {recursoInvalido + 1}.");
        int reservaInvalida = Array.FindIndex(documento.Reservas, item => item is null);
        if (reservaInvalida >= 0)
            throw new InvalidDataException($"Reserva inválida na posição {reservaInvalida + 1}.");
        try
        {
            return AgendaSalas.Restaurar(documento.Recursos, documento.Reservas, documento.ProximoId);
        }
        catch (Exception error) when (
            error is ArgumentException or InvalidOperationException
            or KeyNotFoundException or OverflowException)
        {
            throw new InvalidDataException("O arquivo contém reservas inválidas.", error);
        }
    }

    private static byte[] LerLimitado(string caminho)
    {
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
        var documento = new Documento(1,
            agenda.Recursos().ToArray(), agenda.Reservas().ToArray(), agenda.ProximoId);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(documento, Opcoes);
        if (bytes.Length > LimiteBytes)
            throw new InvalidDataException("O arquivo ultrapassa 1 MB.");

        var pasta = Path.GetDirectoryName(Path.GetFullPath(caminho))!;
        Directory.CreateDirectory(pasta);
        var temporario = Path.Combine(pasta,
            ".agenda-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var arquivo = new FileStream(temporario, FileMode.CreateNew,
                FileAccess.Write, FileShare.None))
            {
                arquivo.Write(bytes);
                arquivo.Flush(flushToDisk: true);
            }
            File.Move(temporario, caminho, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporario)) File.Delete(temporario);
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

    private static void ValidarCaminho(string caminho)
    {
        if (string.IsNullOrWhiteSpace(caminho))
            throw new ArgumentException("O caminho não pode ser vazio.", nameof(caminho));
    }
}
