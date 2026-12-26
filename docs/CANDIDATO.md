# Candidato interno 0.1.2

Fontes da biblioteca local .NET 8 (sem dependências de produção além do runtime), API experimental e cliente React. Ainda não há licença autoral declarada: o pacote de fontes não autoriza redistribuição. O ambiente web é experimental e não inclui migração dos snapshots JSON.

Na raiz do clone, com Python 3 e SDK .NET 8:

```sh
python3 scripts/candidate.py reserva-salas-0.1.2.zip
python3 scripts/test_candidate.py
```

O ZIP usa lista explícita, manifesto SHA-256, metadados fixos e destino novo.
Não contém dados, SDK, binários ou credenciais (`.env.example` só tem campos vazios e identificadores padrão). O teste compara dois ZIPs, verifica todos os hashes, extrai, reconstrói o mesmo ZIP, restaura a biblioteca sem fontes NuGet e executa o consumidor real com dados fictícios. A integração no CI valida, a partir do ZIP, a API com PostgreSQL descartável, os testes xUnit, o exercício de backup/restauração PostgreSQL e o build frontend com teste Chromium. NuGet usa restauração `--locked-mode` e npm usa `npm ci`, com lockfiles versionados. Dependências da aplicação web precisam ser instaladas separadamente conforme [execução](EXECUCAO.md). No pacote extraído, execute
`dotnet run --project examples/Consumer/Consumer.csproj -c Release`.

O consumidor também mede cinco amostras após um aquecimento para salvar,
carregar e copiar 100, 1.000 e 3.000 reservas, sem incluir criação das reservas
ou validações posteriores no tempo medido. Não representa capacidade de produção.

## Recuperação e reversão

Antes de alterar ou migrar dados, use `ArquivoAgenda.CriarBackup(origem, destino)`
com destino novo. A cópia mantém os bytes, inclusive v1, após validar o snapshot.
Para verificar a cópia existente sem migrá-la nem exibir seus registros, chame
`ArquivoAgenda.Inspecionar(caminho)`. A inspeção retorna contagens, recusa
arquivos inválidos ou ausentes e reutiliza as verificações de leitura do backup.
Não certifica gravabilidade, recuperação futura ou identidade da cópia em outra leitura.
Use somente arquivos regulares de dados em diretórios confiáveis. Em Linux, a
leitura rejeita tamanho zero antes da abertura (inclui FIFOs locais), evitando
bloqueio nessa condição. A verificação não classifica todo tipo especial
nem protege contra substituição concorrente do caminho.
Para recuperar, leia a cópia com `Carregar`; mantenha a cópia original e use
outro caminho para salvamentos. Mantenha também o código da versão anterior;
leitores v1 não entendem v2, portanto preserve snapshot v1 antes de migrar.

Os snapshots e backups novos são criados com permissões POSIX 0600 (ou mais
restritivas pela umask). No Windows, controle a ACL da pasta. Não há criptografia,
proteção contra edição hostil de caminhos ou controle entre processos.
Use pastas locais privadas, não sincronizadas, e serialize os acessos externamente.
A gravação sincroniza o arquivo antes de mover; não garante a persistência do
diretório após perda de energia ou disco danificado. Mantenha cópias independentes.

A biblioteca recusa links simbólicos e pontos de reanálise no caminho final de leitura, gravação e backup, inclusive links pendentes. A inspeção de atributos não é atômica com abertura/renomeação; use diretórios privados e confiáveis. Não há verificação de aliases físicos ou links em ancestrais. A regressão usa links simbólicos POSIX e preserva a origem e os destinos.

A recuperação por snapshot é exclusiva da biblioteca. Para a API, use o [procedimento de backup e recuperação PostgreSQL local](EXECUCAO.md#backup-e-recuperação-postgresql-local), que não importa JSON. A restauração é demonstrada somente em outro banco descartável, não sobrescreve a origem e não substitui o planejamento de recuperação de produção. Para reverter alterações web, preserve os dados e o checkout anterior; não rode migrações destrutivas numa base real.
