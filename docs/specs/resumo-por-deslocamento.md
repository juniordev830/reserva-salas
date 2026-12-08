# Resumo diário com deslocamento explícito

`Resumo(codigo, dia, deslocamentoFuso)` conta as reservas com interseção positiva na janela de 08h a 20h, no horário informado. A janela e a validação de deslocamento são as mesmas da disponibilidade: minutos inteiros entre −14h e +14h. Compare instantes absolutos, recorte as pontas e não conte intervalos que apenas tocam a janela.

Some a duração exata das interseções antes de exprimir minutos inteiros (truncar uma vez). Minutos disponíveis são os 720 da janela menos os minutos ocupados informados. Esse total não indica quantos horários discretos de 30 minutos aparecem em `HorariosLivres`. Conte apenas as reservas do recurso solicitado; a consulta não modifica reservas nem snapshots.

O método anterior `Resumo(codigo, dia)` continua agrupando pela data registrada na própria reserva. Um consumidor pode escolher a nova sobrecarga somente quando souber o deslocamento que define sua janela de consulta. Não inferir fuso do servidor, de outra reserva ou do calendário.

Aceitação com reservas fictícias: dois períodos completos e adjacentes em +06h e −06h, na mesma data registrada, ocupam 720 minutos cada na janela correspondente. A sobrecarga antiga continua agregando os dois. Reservas que cruzam abertura ou fechamento contam apenas o trecho interno, mesmo quando a data registrada for outra.
