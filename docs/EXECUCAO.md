# Ambiente local para salas

Este protótipo é independente da agenda JSON. Use uma base PostgreSQL 16 vazia e dados fictícios. As migrações não importam arquivos da agenda.

1. Copie `.env.example` para `.env`. Defina valores distintos para a senha do banco e a chave de assinatura usando `openssl rand -hex 32` para cada um. Mantenha esse arquivo fora do Git.
2. Execute `docker compose up --build`. A API em http://localhost:8080/health usa a porta local do computador. A migração inicial requer permissão para instalar btree_gist, que impede que duas reservas usem a mesma sala no mesmo período. Fora do Compose, ative ApplyMigrations apenas ao inicializar uma base de desenvolvimento controlada.
3. Em frontend, com Node 24, rode `npm install` e `npm run dev`. Acesse http://localhost:5173. Use um token de acesso de curta duração de um emissor de teste com sub, exp, iss e aud válidos. O formulário mantém o token em memória até o recarregamento.
4. O modo local usa HS256 e o emissor e público configurados em .env. Para validação OIDC, defina Jwt__Authority com a URL HTTPS do provedor na API e configure Jwt__Audience. Nesse modo a API exige a assinatura do provedor. A obtenção do token ocorre fora da aplicação.
5. Um administrador com papel admin cria salas por POST /api/rooms com um corpo como `{"name":"Sala A","capacity":4}`. Cada usuário consulta e cancela as próprias reservas. Administradores podem consultar e cancelar todas.

O CI valida o esquema e usa credenciais efêmeras para verificar permissões, concorrência e intervalos adjacentes. O fluxo externo do provedor precisa ser homologado antes de implantação. Não exponha o ambiente de desenvolvimento à internet.
