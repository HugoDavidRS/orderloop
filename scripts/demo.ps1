<#
.SYNOPSIS
    Manda pedidos de ejemplo al sistema levantado con docker compose y muestra cómo terminan.
.EXAMPLE
    ./scripts/demo.ps1
    ./scripts/demo.ps1 -Pedidos 30
#>
param(
    [string]$Pedidos_Url = "http://localhost:8081",
    [int]$Pedidos = 12
)

$ErrorActionPreference = "Stop"
$catalogo = Invoke-RestMethod "$Pedidos_Url/products"
Write-Host "Catálogo: $($catalogo.Count) productos"

$ids = @()
for ($i = 1; $i -le $Pedidos; $i++) {
    # Cada cuarto pedido usa un cliente con tarjeta bloqueada para mostrar la compensación.
    $cliente = if ($i % 4 -eq 0) { "bloqueado-$i" } else { "cliente-$i" }
    $producto = $catalogo[(Get-Random -Maximum $catalogo.Count)]
    $cuerpo = @{ customerId = $cliente; lines = @(@{ sku = $producto.sku; quantity = (Get-Random -Minimum 1 -Maximum 3) }) } | ConvertTo-Json -Depth 4
    $pedido = Invoke-RestMethod "$Pedidos_Url/orders" -Method Post -ContentType "application/json" -Body $cuerpo `
        -Headers @{ "Idempotency-Key" = [guid]::NewGuid().ToString() }
    $ids += $pedido.id
}

Start-Sleep -Seconds 3
$ids | ForEach-Object { Invoke-RestMethod "$Pedidos_Url/orders/$_" } |
    Select-Object @{ n = "Pedido"; e = { $_.id.Substring(0, 8) } }, customerId, status, total, rejectionReason |
    Format-Table -AutoSize
