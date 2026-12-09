#!/bin/sh
# Arranque de n8n para la demostración. La primera vez importa la credencial de Telegram
# (sin el token: n8n lo toma de TELEGRAM_BOT_TOKEN con CREDENTIALS_OVERWRITE_DATA) y los
# dos flujos, ya activos. Después respeta lo que cambies en el editor.
set -e
marca=/home/node/.n8n/.demo-importada
if [ ! -f "$marca" ]; then
  # n8n crea su clave de cifrado al arrancar por primera vez, y sin ella no importa credenciales:
  # se arranca una vez, se espera a que responda y se detiene.
  n8n start &
  pid=$!
  until wget -qO /dev/null http://127.0.0.1:5678/healthz/readiness 2>/dev/null; do sleep 2; done
  kill "$pid"
  wait "$pid" || true
  n8n import:credentials --input=/n8n/credenciales/telegram.json
  n8n import:workflow --separate --input=/n8n/flujos
  # Publicados quedan activos: corren solos según su horario.
  n8n publish:workflow --id=resumenDiarioVentas
  n8n publish:workflow --id=alertaPendientesSunat
  touch "$marca"
fi
exec n8n start
