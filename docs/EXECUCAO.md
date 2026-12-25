# Ambiente local para salas

Este protótipo é independente da agenda JSON. Use uma base PostgreSQL 16 vazia e dados fictícios. As migrações não importam arquivos da agenda.

1. Copie `.env.example` para `.env`. Defina valores distintos para a senha do banco e a chave de assinatura usando `openssl rand -hex 32` para cada um. Mantenha esse arquivo fora do Git.
2. Execute `docker compose up --build`. A API em http://localhost:8080/health usa a porta local do computador. A migração inicial requer permissão para instalar btree_gist, que impede que duas reservas usem a mesma sala no mesmo período. Fora do Compose, ative ApplyMigrations apenas ao inicializar uma base de desenvolvimento controlada.
3. Em frontend, com Node 24, rode `npm ci` e `npm run dev`. Acesse http://localhost:5173. Use um token de acesso de curta duração de um emissor de teste com `sub` textual único (não vazio, até 200 caracteres, sem controles nem aliases concorrentes), `exp`, `iss` e `aud` válidos. O formulário mantém o token em memória até o recarregamento. Trocar ou limpar o token invalida as respostas antigas e limpa dados e erros; uma operação já recebida pelo servidor pode ter sido concluída.
4. O modo local usa HS256 e o emissor e público configurados em .env. Para validação OIDC, defina Jwt__Authority com a URL HTTPS do provedor na API e configure Jwt__Audience. Nesse modo a API exige a assinatura do provedor. Em ambos os modos, o público configurado deve corresponder exatamente a um valor de `aud`, inclusive maiúsculas/minúsculas e barra final; não use `reserva-salas/` se o público definido é `reserva-salas`. Uma lista de públicos é aceita se contiver o valor exato ([RFC 7519, seção 4.1.3](https://www.rfc-editor.org/rfc/rfc7519.html#section-4.1.3)). O teste HTTP local verifica a distinção com tokens HS256 fictícios. A obtenção do token ocorre fora da aplicação.
5. Um administrador com papel admin cria salas por POST /api/rooms com um corpo como `{"name":"Sala A","capacity":4}`. Cada usuário consulta e cancela as próprias reservas. Administradores autenticados com sujeito válido podem consultar e cancelar todas. Um cancelamento de ID inexistente ou reservado por outro usuário retorna 404, de modo a não revelar a existência de reservas alheias. Nomes de salas não podem conter caracteres de controle. As datas da API devem estar em UTC, com até seis casas decimais (microssegundos), e fim posterior ao início; o cliente converte o horário local em UTC.

O CI valida o esquema e usa credenciais efêmeras para verificar permissões, público JWT exato, sujeito, concorrência, intervalos adjacentes e precisão. O teste de Chromium simula respostas HTTP e confirma que uma resposta atrasada de outro token não altera a sessão atual. O teste utiliza `npm run test:browser` após `npm ci`, `npm run build` e `npx playwright-core install chromium`. O fluxo externo do provedor precisa ser homologado antes de implantação. Não exponha o ambiente de desenvolvimento à internet.


## Backup e recuperação PostgreSQL local

A cópia da biblioteca JSON não protege a API. Para a base experimental, em
Linux/POSIX com Python 3 e clientes `psql`, `pg_dump` e `pg_restore` da mesma
versão principal do servidor de origem **e do servidor de recuperação** (16 com
16, 17 com 17), prepare uma pasta **nova e privada**, fora do
repositório e sob ancestrais controlados pelo operador:

```sh
umask 077
backup_dir="$(mktemp -d)"
export PGHOST=127.0.0.1 PGPORT=5432 PGDATABASE=reservas PGUSER=reservas
# Configure a autenticação local autorizada, preferencialmente PGPASSFILE
# apontando para arquivo privado (0600); não grave senha na linha de comando.
python3 scripts/postgres_backup.py "$backup_dir/reservas.dump"
```

O utilitário exige as quatro variáveis de conexão explícitas (IPv4/IPv6 loopback
e identificadores simples); confere as versões de `pg_dump` e `pg_restore` contra
a versão principal da origem por uma consulta somente leitura. Um cliente mais
novo pode emitir configurações desconhecidas no servidor anterior; não é aceito
no fluxo local. O utilitário utiliza `pg_dump` em formato customizado e
`pg_restore --list` para conferir o índice. Ele só publica um arquivo privado
0600 completo, sem substituir um destino existente (inclusive links).
Uma falha não deve apagar uma cópia anterior; confira o arquivo antes de
repetir se já existir. O processo não cria ou modifica tabelas na origem.
A listagem do índice não verifica integralmente os dados; execute uma
restauração de ensaio separada.

**Não use a origem como destino.** Em uma instância de teste descartável,
sem a aplicação conectada e com a extensão `btree_gist` disponível, crie um
banco vazio com nome diferente (se já existir, interrompa):

```sh
createdb --no-password --template=template0 reservas_recuperacao_teste &&
pg_restore --no-password --single-transaction --exit-on-error \
  --no-owner --no-privileges --dbname=reservas_recuperacao_teste \
  "$backup_dir/reservas.dump"
```

A recuperação não usa `--clean` nem altera o banco de origem. Use somente
arquivos de uma origem confiável; restaurar um arquivo PostgreSQL executa os
comandos contidos nele. Depois compare dados e sequências, valide o histórico
das migrações, as restrições e o fluxo de reserva antes de usar a cópia.
O teste `tests/postgres_recovery.py`, executado pelo CI após o teste HTTP,
faz essa verificação em bancos descartáveis únicos com os clientes que já vêm
na imagem PostgreSQL 16 do serviço, trocando o arquivo fictício por stdin/stdout
sem montá-lo no contêiner; compara fingerprints sem
imprimir identificadores, testa colisão de horários, continuação da identidade,
versões incompatíveis, permissões restritas, destinos/links existentes, corrida de publicação,
limpeza de falhas e arquivo truncado. Não execute esse teste numa base real.

A cópia contém dados e identificadores de responsáveis, **sem criptografia**.
O diretório privado é uma proteção local, não protege contra o próprio usuário,
administradores ou acesso ao disco; mantenha cópias independentes e controle
a retenção. O utilitário não cobre ACLs Windows, backup físico/PITR, roles
globais, privilégios/owners originais, rotação automática, quotas ou plano de
desastre de produção. Restaure com permissões apropriadas à base de teste.
A proteção de caminho pressupõe ancestrais controlados; não use diretórios
compartilhados. `pg_dump` tem limite de 120 s no utilitário local.

Referências oficiais:
[pg_dump](https://www.postgresql.org/docs/17/app-pgdump.html) e
[pg_restore](https://www.postgresql.org/docs/17/app-pgrestore.html).
