[CmdletBinding()]
param(
    [string] $Dataset = (Join-Path $env:USERPROFILE 'Downloads\Vigil-Fall-2026.json'),
    [switch] $Apply
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$inputFile = (Resolve-Path -LiteralPath $Dataset).Path
$previous = @($env:ASPNETCORE_ENVIRONMENT, $env:ConnectionStrings__Default)
Push-Location $root
try {
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:ConnectionStrings__Default = 'Server=localhost;Database=VigilFall2026;Trusted_Connection=True;TrustServerCertificate=True'
    $mode = if ($Apply) { 'apply' } else { 'check' }
    dotnet run --project src/ExamDuty.Web --configuration Release --no-launch-profile -- --evaluation $mode $inputFile
    if ($LASTEXITCODE -ne 0) { throw 'Evaluation did not complete. The launcher profile was not changed.' }
    if ($Apply) {
        Set-Content -LiteralPath (Join-Path $root '.vigil-fall-2026') -Value 'VigilFall2026' -Encoding Ascii
        Write-Host 'Start-Vigil.bat will use the evaluation. Stop any existing local instance before starting it.'
    }
}
finally {
    $env:ASPNETCORE_ENVIRONMENT, $env:ConnectionStrings__Default = $previous
    Pop-Location
}
