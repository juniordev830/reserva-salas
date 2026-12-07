# Primeira vaga que comporta o grupo

O consumidor local pode indicar dia, duração, deslocamento de fuso e tamanho
do grupo sem consultar cada recurso manualmente.

## Critérios de aceitação

- `PrimeiroHorarioLivre` retorna código do recurso, início e fim da opção
  mais cedo entre recursos com capacidade suficiente. Em empate de horário,
  vence o código em ordem alfabética, sem distinção de maiúsculas.
- Usa a mesma grade de 30 minutos, expediente e regra de conflitos da consulta
  de um único recurso. Retorna `null` se não houver opção.
- Rejeita tamanho de grupo fora de 1 a 500 e valida duração e fuso mesmo
  quando não há recursos elegíveis.
- A consulta não reserva, não modifica a agenda nem expõe responsáveis.
  O formato JSON e a consulta de um recurso permanecem inalterados.
