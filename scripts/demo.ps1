<#
.SYNOPSIS
    Manda pedidos de ejemplo al sistema levantado con docker compose y muestra cómo terminan.
.DESCRIPTION
    Pedidos aleatorios del catálogo (uno de cada cuatro con tarjeta bloqueada) y, al final, dos
    pedidos fijos: uno sin existencias suficientes y otro por encima del límite de crédito.
.EXAMPLE
    ./scripts/demo.ps1
    ./scripts/demo.ps1 -Pedidos 30
#>
param(
    [string]$Url = "http://localhost:8081",
    [int]$Pedidos = 10
)

$ErrorActionPreference = "Stop"

function Enviar-Pedido([string]$Cliente, [string]$Sku, [int]$Cantidad) {
    $cuerpo = @{ customerId = $Cliente; lines = @(@{ sku = $Sku; quantity = $Cantidad }) } | ConvertTo-Json -Depth 4
    $pedido = Invoke-RestMethod "$Url/orders" -Method Post -ContentType "application/json" -Body $cuerpo `
        -Headers @{ "Idempotency-Key" = [guid]::NewGuid().ToString() }
    return $pedido.id
}

$catalogo = Invoke-RestMethod "$Url/products"
Write-Host "Catálogo: $($catalogo.Count) productos. Enviando $($Pedidos + 2) pedidos..."

$ids = @()
for ($i = 1; $i -le $Pedidos; $i++) {
    $cliente = if ($i % 4 -eq 0) { "bloqueado-$i" } else { "cliente-$i" }
    $producto = $catalogo[(Get-Random -Maximum $catalogo.Count)]
    $ids += Enviar-Pedido $cliente $producto.sku (Get-Random -Minimum 1 -Maximum 3)
}
$ids += Enviar-Pedido "cliente-existencias" "LAP-006" 5
$ids += Enviar-Pedido "cliente-limite" "LAP-006" 2

Start-Sleep -Seconds 3
$ids | ForEach-Object { Invoke-RestMethod "$Url/orders/$_" } |
    Select-Object @{ n = "Pedido"; e = { $_.id.Substring(28) } }, @{ n = "Cliente"; e = { $_.customerId } },
        @{ n = "Estado"; e = { $_.status } }, @{ n = "Total"; e = { $_.total } }, @{ n = "Motivo"; e = { $_.rejectionReason } } |
    Format-Table -AutoSize
