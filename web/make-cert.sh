#!/bin/sh
# Självsignerat cert så att Quest-webbläsaren får en "secure context"
# (WebXR och getUserMedia kräver HTTPS när man inte kör på localhost).
# Certet täcker localhost och datorns nuvarande LAN-IP. Kör om om IP:n byts.
set -e
cd "$(dirname "$0")/.."
mkdir -p certs
IP=$(ipconfig getifaddr en0 2>/dev/null || ipconfig getifaddr en1 2>/dev/null || echo 127.0.0.1)
openssl req -x509 -newkey rsa:2048 -nodes -days 825 \
  -keyout certs/key.pem -out certs/cert.pem \
  -subj "/CN=t2-scanner" \
  -addext "subjectAltName=DNS:localhost,IP:127.0.0.1,IP:${IP}" >/dev/null 2>&1
echo "Cert skapat för localhost och ${IP} → certs/"
