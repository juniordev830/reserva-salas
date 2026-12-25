using ReservaSalas;
using System.Diagnostics;

var folder = Directory.CreateTempSubdirectory("reserva-consumer-");
try
{
    var source = Path.Combine(folder.FullName, "agenda.json");
    var backup = Path.Combine(folder.FullName, "backup.json");
    var day = new DateTimeOffset(2026, 11, 7, 9, 0, 0, TimeSpan.FromHours(-3));
    var agenda = new AgendaSalas();
    agenda.CadastrarRecurso("sala", "Sala fictícia", 8);
    var reservation = agenda.Reservar("sala", "Pessoa fictícia", day, day.AddHours(1), 3);
    agenda.Cancelar(reservation.Id);
    ArquivoAgenda.Salvar(agenda, source);
    ArquivoAgenda.CriarBackup(source, backup);
    var recovered = ArquivoAgenda.Carregar(backup);
    if (recovered.Cancelamentos().Count != 1 || recovered.Reservar("sala", "Outra pessoa", day, day.AddHours(1), 2).Id != 2 ||
        !File.ReadAllBytes(source).SequenceEqual(File.ReadAllBytes(backup)))
        throw new InvalidOperationException("Recuperação incompleta");
    Console.WriteLine("Consumidor: cadastro, reserva, cancelamento, backup, restauração e sequência OK");
    foreach (var count in new[] { 100, 1000, 3000 })
    {
        var sample = new AgendaSalas();
        sample.CadastrarRecurso("sala", "Sala fictícia", 8);
        for (var i = 0; i < count; i++)
        {
            var start = day.AddDays(i);
            sample.Reservar("sala", "Pessoa fictícia", start, start.AddHours(1), 2);
        }
        var measured = new List<double>();
        for (var i = 0; i < 6; i++)
        {
            var copy = Path.Combine(folder.FullName, $"copy-{count}-{i}.json");
            var watch = Stopwatch.StartNew();
            ArquivoAgenda.Salvar(sample, source);
            var loaded = ArquivoAgenda.Carregar(source);
            ArquivoAgenda.CriarBackup(source, copy);
            watch.Stop();
            if (loaded.Reservas().Count != count || !File.ReadAllBytes(source).SequenceEqual(File.ReadAllBytes(copy)))
                throw new InvalidOperationException("Snapshot incompleto");
            if (i > 0) measured.Add(watch.Elapsed.TotalMilliseconds);
        }
        measured.Sort();
        Console.WriteLine($"{count} reservas, {new FileInfo(source).Length} bytes: mediana {measured[2]:F2} ms (salvar, carregar, backup)");
    }
}
finally { folder.Delete(recursive: true); }
