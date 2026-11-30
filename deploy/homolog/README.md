# Homologação: nginx da VM

O nginx da VM recebe o tráfego do proxy HTTPS externo e o repassa aos containers. Os nomes dos sites vêm do `.env` desta pasta na VM (modelo em `.env.example`).

## Gerar e aplicar a configuração

Na VM, em `~/laboratorios-homol/deploy/homolog`, com `nginx/laboratorios-homol.conf.template` e o `.env` atualizados:

```bash
set -a; . ./.env; set +a
envsubst '${NGINX_PORTAL_HOST} ${NGINX_API_HOST} ${NGINX_AUTH_HOST}' < nginx/laboratorios-homol.conf.template > nginx/laboratorios-homol.conf
sudo cp nginx/laboratorios-homol.conf /etc/nginx/sites-available/laboratorios-homol.conf && sudo nginx -t && sudo systemctl reload nginx
```

A lista de variáveis do `envsubst` é obrigatória: sem ela, o comando apagaria as variáveis do próprio nginx, como `$host`.

## Avisos em tempo real

`/portal-api/api/events` é um fluxo SSE. A regra dele desliga o buffer do nginx e repassa `X-Accel-Buffering: no` ao proxy HTTPS externo, caso ele também seja um nginx. Sem isso, o proxy acumula os avisos e a lista de equipamentos fica parada em "Atualizando".
