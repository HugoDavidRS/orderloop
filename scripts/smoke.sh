#!/usr/bin/env bash
# Prueba de humo contra docker compose: un pedido debe confirmarse y otro rechazarse por pago.
set -euo pipefail
base="${ORDERS_URL:-http://localhost:8081}"

for _ in $(seq 1 60); do
  curl -fsS "$base/health/ready" >/dev/null 2>&1 && break
  sleep 2
done

place() {
  curl -fsS "$base/orders" -H 'content-type: application/json' -d "$1" | python3 -c 'import sys, json; print(json.load(sys.stdin)["id"])'
}

wait_status() {
  for _ in $(seq 1 60); do
    status=$(curl -fsS "$base/orders/$1" | python3 -c 'import sys, json; print(json.load(sys.stdin)["status"])')
    if [ "$status" = "$2" ]; then echo "pedido $1: $status"; return 0; fi
    sleep 1
  done
  echo "pedido $1 quedó en $status, se esperaba $2" >&2
  return 1
}

ok=$(place '{"customerId":"smoke-ok","lines":[{"sku":"TEC-001","quantity":1}]}')
declined=$(place '{"customerId":"bloqueado-smoke","lines":[{"sku":"MOU-002","quantity":1}]}')
wait_status "$ok" Confirmed
wait_status "$declined" Rejected
