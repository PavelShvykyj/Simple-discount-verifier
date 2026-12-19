$ErrorActionPreference = 'Stop'

$project = Join-Path $PSScriptRoot 'CertificateBatchIssuer.csproj'
$temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$catalog = Join-Path $temp "certificate-batch-test-$([Guid]::NewGuid().ToString('N'))"

function Invoke-Issuer {
    dotnet run --no-build --project $project -- @args
    if ($LASTEXITCODE -ne 0) {
        throw "CertificateBatchIssuer failed with exit code $LASTEXITCODE."
    }
}

try {
    dotnet build $project --nologo
    if ($LASTEXITCODE -ne 0) { throw 'CertificateBatchIssuer build failed.' }

    Invoke-Issuer issue $catalog 1000 170.00
    $first = Get-Content -LiteralPath (Join-Path $catalog 'batch-1.json') -Raw | ConvertFrom-Json
    $numbers = @($first.certificates.number)
    if ($first.batch -ne 1 -or $numbers.Count -ne 1000 -or
        @($numbers | Sort-Object -Unique).Count -ne 1000 -or
        @($numbers | Where-Object { $_ -lt 1000 -or $_ -gt 999999 }).Count -ne 0) {
        throw 'Invalid first batch or duplicate certificate numbers.'
    }

    $print = Join-Path $catalog 'print-1.csv'
    $registrar = Join-Path $catalog 'register-1.json'
    $expectedPrint = (Get-FileHash -LiteralPath $print).Hash
    $expectedRegistrar = (Get-FileHash -LiteralPath $registrar).Hash
    Remove-Item -LiteralPath $print, $registrar
    Invoke-Issuer export $catalog 1
    if ((Get-FileHash -LiteralPath $print).Hash -ne $expectedPrint -or
        (Get-FileHash -LiteralPath $registrar).Hash -ne $expectedRegistrar) {
        throw 'Re-export changed the certificate data.'
    }

    Invoke-Issuer issue $catalog 1 250.50
    $second = Get-Content -LiteralPath (Join-Path $catalog 'batch-2.json') -Raw | ConvertFrom-Json
    if ($second.batch -ne 2 -or $second.nominal -cne '250.50') {
        throw 'Unexpected second batch number or nominal.'
    }

    $fixture = Join-Path $catalog 'fixture'
    New-Item -ItemType Directory -Path $fixture | Out-Null
    '{"batch":2,"nominal":"170.00","certificates":[{"number":4693,"code":"GC2-0046934"}]}' |
        Set-Content -Encoding UTF8 -LiteralPath (Join-Path $fixture 'batch-2.json')
    Invoke-Issuer export $fixture 2
    $row = Import-Csv -LiteralPath (Join-Path $fixture 'print-2.csv')
    $entry = Get-Content -LiteralPath (Join-Path $fixture 'register-2.json') -Raw | ConvertFrom-Json
    if ($row.visibleNumber -cne '2-4693' -or $row.qrCode -cne 'GC2-0046934' -or
        $row.nominal -cne '170.00' -or $entry.code -cne $row.qrCode -or $entry.nominal -cne $row.nominal) {
        throw 'The shared QR code example did not match both exports.'
    }

    Write-Host 'Certificate batch checks passed.'
}
finally {
    if ((Test-Path -LiteralPath $catalog) -and (Split-Path -Parent (Resolve-Path -LiteralPath $catalog).Path) -eq
        $temp.TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar)) {
        Remove-Item -LiteralPath $catalog -Recurse
    }
}
