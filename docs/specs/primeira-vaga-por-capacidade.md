# Primeira vaga que comporta o grupo

O consumidor local pode indicar dia, duração, deslocamento de fuso e tamanho
do grupo sem consultar cada recurso manualmente.

## Critérios de aceitação

- `PrimeiroHorarioLivre` retorna código do recurso, início e fim da opção
  mais cedo entre recursos com capacidade suficiente. Em empate de horário,
  vence o código em ordem alfabética, sem distinção de maiúsculas.
- Usa a mesma grade de 30 minutos, expediente e regra de conflitos da consulta
  de um único recurso. Retorna `null` se não houver opção.
- A sobrecarga com `TimeOnly aPartirDe` interpreta a hora no deslocamento da
  consulta e considera apenas inícios iguais ou posteriores a ela, sem mudar
  a grade: 13h15 admite 13h30, e 13h30 também admite 13h30. Um limite anterior
  à abertura não muda a janela. Se a próxima opção não couber até o fechamento,
  retorna `null` sem mudar de dia.
- Rejeita tamanho de grupo fora de 1 a 500 e valida duração e fuso mesmo
  quando não há recursos elegíveis.
- A consulta não reserva, não modifica a agenda nem expõe responsáveis.
  O formato JSON e a consulta de um recurso permanecem inalterados.

## Prévia para reserva existente

- `AlternativasReagendamento(id, dia, deslocamentoFuso, aPartirDe)` preserva
  duração e grupo atuais, exclui somente a reserva ativa identificada da
  verificação de conflito e usa os mesmos filtros da consulta por capacidade.
- Devolve a primeira opção de cada recurso compatível em ordem de horário
  e código, numa lista somente leitura; não divulga responsáveis.
- Rejeita ID inexistente ou cancelado e mantém o estado intacto. Não cancela,
  não grava e não confirma a transferência; `Reagendar` valida novamente.
