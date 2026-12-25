# Transferir uma reserva com o grupo atualizado

- A API de domínio em memória aceita sala, novo intervalo e quantidade de
  participantes na mesma chamada de reagendamento.
- A combinação é validada antes de alterar a reserva. Conflito e excesso de
  capacidade não mudam a lista nem exigem cancelar e recriar a reserva.
- ID e responsável são preservados; os overloads antigos mantêm a quantidade
  anterior. O arquivo continua no mesmo formato e só muda em Salvar explícito.
