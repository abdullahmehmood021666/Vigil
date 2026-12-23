[CmdletBinding(DefaultParameterSetName = 'Local')]
param(
    [switch] $Original,
    [Parameter(ParameterSetName = 'LAN', Mandatory = $true)][switch] $LAN,
    [Parameter(ParameterSetName = 'LAN')][string] $LanAddress,
    [Parameter(ParameterSetName = 'LAN')][ValidateRange(1024,65535)][int] $LanPort = 5443,
    [Parameter(ParameterSetName = 'Docker')][switch] $Docker,
    [Parameter(ParameterSetName = 'AdminPassword')][switch] $AdminPassword
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
Set-Location $projectRoot

function Write-Stage([string] $message) {
    Write-Host "`n==> $message" -ForegroundColor Cyan
}

function Test-AppReady([string] $uri) {
    try {
        $response = Invoke-RestMethod -Uri $uri -TimeoutSec 3
        return $response.status -eq 'ok'
    }
    catch {
        return $false
    }
}

function Get-DockerPath {
    $dockerCommand = Get-Command docker -ErrorAction SilentlyContinue
    if ($dockerCommand) { return $dockerCommand.Source }
    foreach ($directory in Get-DockerDesktopFolders) {
        $candidate = Join-Path $directory 'resources\bin\docker.exe'
        if (Test-Path -LiteralPath $candidate) { return $candidate }
    }
    throw 'Docker Desktop CLI was not found. Repair Docker Desktop, then reopen this launcher.'
}

function Get-DockerDesktopFolders {
    Join-Path $env:LOCALAPPDATA 'Programs\DockerDesktop'
    Join-Path $env:ProgramFiles 'Docker\Docker'
}

function Start-DockerMode {
    $script:dockerPath = Get-DockerPath
    $dockerBin = Split-Path -Parent $script:dockerPath
    if (($env:Path -split ';') -notcontains $dockerBin) { $env:Path = "$dockerBin;$env:Path" }

    try {
        & $script:dockerPath info --format '{{.ServerVersion}}' *> $null
        $engineReady = $LASTEXITCODE -eq 0
    }
    catch { $engineReady = $false }

    if (-not $engineReady) {
        Write-Stage 'Opening Docker Desktop'
        $desktop = Get-DockerDesktopFolders | ForEach-Object {
            Join-Path $_ 'Docker Desktop.exe'
        } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if (-not $desktop) { throw 'Docker Desktop.exe could not be found.' }
        Start-Process -FilePath $desktop -WindowStyle Hidden
        $engineDeadline = (Get-Date).AddMinutes(3)
        while ((Get-Date) -lt $engineDeadline) {
            try {
                & $script:dockerPath info --format '{{.ServerVersion}}' *> $null
                if ($LASTEXITCODE -eq 0) { break }
            }
            catch { }
            Write-Host 'Waiting for Docker Engine...'
            Start-Sleep -Seconds 5
        }
        if ($LASTEXITCODE -ne 0) { throw 'Docker Engine did not become ready within 3 minutes.' }
    }

    $envFile = Join-Path $projectRoot '.env'
    if (-not (Test-Path $envFile)) {
        $bytes = New-Object byte[] 24
        $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
        try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
        $sqlSecret = -join ($bytes | ForEach-Object { $_.ToString('X2') })
        $settings = @(
            '# Generated for this computer by Start-Vigil.bat. Do not share this file.'
            "MSSQL_SA_PASSWORD=VigilSql!${sqlSecret}aA9"
        )
        [IO.File]::WriteAllLines($envFile, $settings, [Text.UTF8Encoding]::new($false))
    }
    elseif ((Get-Content $envFile -Raw) -match 'LocalOnly_ChangeThis') {
        throw 'The .env file has example passwords. Remove it and rerun the launcher to generate private local passwords.'
    }

    Write-Stage 'Building and starting Docker services'
    & $script:dockerPath compose up --build -d
    if ($LASTEXITCODE -ne 0) { throw 'Docker Compose failed to start. Review its error above.' }

    $healthUri = 'http://localhost:8080/health'
    $deadline = (Get-Date).AddMinutes(5)
    while ((Get-Date) -lt $deadline -and -not (Test-AppReady $healthUri)) {
        Write-Host 'Waiting for SQL Server, migrations, and the web app...'
        Start-Sleep -Seconds 5
    }
    if (-not (Test-AppReady $healthUri)) {
        & $script:dockerPath compose logs --tail 100
        throw 'The Docker app did not become healthy within 5 minutes.'
    }

    Write-Host "`nVigil is ready at $healthUri" -ForegroundColor Green
    Start-Process 'http://localhost:8080'
    & $script:dockerPath compose logs --follow --tail 30 web
}

function Initialize-VigilLan {
    $candidates = @(Get-NetConnectionProfile | Where-Object NetworkCategory -eq 'Private' | ForEach-Object {
        Get-NetIPAddress -InterfaceIndex $_.InterfaceIndex -AddressFamily IPv4 |
            Where-Object { $_.AddressState -eq 'Preferred' -and $_.IPAddress -match '^(10\.|192\.168\.|172\.(1[6-9]|2[0-9]|3[01])\.)' }
    })
    if ($LanAddress) { $candidates = @($candidates | Where-Object IPAddress -eq $LanAddress) }
    if ($candidates.Count -ne 1) {
        throw 'Connect to a trusted Windows Private Wi-Fi or Ethernet network. If it has multiple private IPv4 addresses, specify -LanAddress.'
    }
    $sqlTarget = New-Object System.Data.SqlClient.SqlConnectionStringBuilder -ArgumentList $env:ConnectionStrings__Default
    if (-not $sqlTarget.IntegratedSecurity -or $sqlTarget.DataSource -notin @('localhost', '.', '127.0.0.1')) {
        throw 'LAN mode requires Windows authentication to the local SQL Server instance.'
    }
    $address = $candidates[0].IPAddress
    $subject = "CN=Vigil LAN $address"
    $cert = Get-ChildItem 'Cert:\CurrentUser\My' |
        Where-Object { $_.Subject -eq $subject -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(1) } |
        Sort-Object NotAfter -Descending | Select-Object -First 1
    if (-not $cert) {
        $cert = New-SelfSignedCertificate -Subject $subject -TextExtension @("2.5.29.17={text}IPAddress=$address") -Type SSLServerAuthentication -CertStoreLocation 'Cert:\CurrentUser\My' -KeyExportPolicy NonExportable -NotAfter (Get-Date).AddMonths(3)
    }
    $folder = Join-Path $env:LOCALAPPDATA 'Vigil\LAN'
    [void](New-Item -ItemType Directory -Path $folder -Force)
    $publicCertificate = Join-Path $folder "Vigil-LAN-$address.cer"
    [void](Export-Certificate -Cert $cert -FilePath $publicCertificate -Force)
    $env:Vigil__Lan = 'true'
    $env:Kestrel__Endpoints__Local__Url = 'http://localhost:5135'
    $env:Kestrel__Endpoints__Lan__Url = "https://$($address):$LanPort"
    $env:Kestrel__Endpoints__Lan__Certificate__Subject = "Vigil LAN $address"
    $env:Kestrel__Endpoints__Lan__Certificate__Store = 'My'
    $env:Kestrel__Endpoints__Lan__Certificate__Location = 'CurrentUser'
    $env:Kestrel__Endpoints__Lan__Certificate__AllowInvalid = 'true'
    Write-Stage "LAN URL: https://$($address):$LanPort"
    Write-Host "Client certificate: $publicCertificate"
    Write-Host "Certificate SHA-256: $((Get-FileHash -LiteralPath $publicCertificate).Hash)"
    Write-Host "If blocked, allow TCP $LanPort on $address for LocalSubnet and the Private profile. See the evaluation guide."
}

try {
    if (-not $Docker -and -not $Original -and -not $env:ConnectionStrings__Default -and
        (Test-Path -LiteralPath (Join-Path $projectRoot '.vigil-fall-2026'))) {
        $env:ConnectionStrings__Default = 'Server=localhost;Database=VigilFall2026;Trusted_Connection=True;TrustServerCertificate=True'
        Write-Stage 'Local evaluation database: VigilFall2026'
    }
    if ($AdminPassword) {
        $env:ASPNETCORE_ENVIRONMENT = 'Development'
        dotnet run --project 'src/ExamDuty.Web' --configuration Release --no-launch-profile -- --local-admin-password
        if ($LASTEXITCODE -ne 0) { throw 'Administrator password setup did not complete.' }
    }
    elseif ($Docker) {
        Start-DockerMode
    }
    else {
        Write-Stage 'Checking .NET 9 and local SQL Server'
        $sdkVersion = (& dotnet --version).Trim()
        if ($LASTEXITCODE -ne 0 -or $sdkVersion -notmatch '^9\.') {
            throw "This project needs the .NET 9 SDK. Detected: $sdkVersion"
        }

        $readyUri = 'http://localhost:5135/health'
        if ((Test-AppReady $readyUri) -and $LAN) {
            throw 'Close the running Vigil instance before starting with -LAN.'
        }
        if (Test-AppReady $readyUri) {
            Write-Host 'Vigil is already running.' -ForegroundColor Green
            Start-Process 'http://localhost:5135'
            return
        }

        if ($env:ConnectionStrings__Default) {
            Write-Host 'Using the configured SQL Server connection.'
        }
        else {
            $sqlService = Get-Service -Name MSSQLSERVER -ErrorAction SilentlyContinue
            if (-not $sqlService) { throw 'SQL Server default instance is not installed. Install it or run Start-Vigil.bat -Docker.' }
            if ($sqlService.Status -ne 'Running') {
                Write-Host 'Starting SQL Server service...'
                Start-Service -Name MSSQLSERVER
                $sqlService.WaitForStatus('Running', [TimeSpan]::FromSeconds(30))
            }
        }

        $env:ASPNETCORE_ENVIRONMENT = if ($LAN) { 'Production' } else { 'Development' }
        if ($LAN) {
            if (-not $env:ConnectionStrings__Default) {
                $env:ConnectionStrings__Default = 'Server=localhost;Database=Vigil;Trusted_Connection=True;TrustServerCertificate=True'
            }
            Initialize-VigilLan
        }

        Write-Stage 'Building Vigil and restoring packages if needed'
        & dotnet build 'src/ExamDuty.Web' --configuration Debug --verbosity minimal
        if ($LASTEXITCODE -ne 0) { throw 'Vigil could not build. Review the build error above.' }

        Write-Stage 'Starting Vigil and checking database migrations'
        $env:ASPNETCORE_URLS = 'http://localhost:5135'
        $webProcess = Start-Process -FilePath 'dotnet' `
            -ArgumentList @('run', '--project', 'src/ExamDuty.Web', '--configuration', 'Debug', '--no-build', '--no-launch-profile') `
            -WorkingDirectory $projectRoot -NoNewWindow -PassThru

        $deadline = (Get-Date).AddMinutes(2)
        while ((Get-Date) -lt $deadline -and -not (Test-AppReady $readyUri)) {
            if ($webProcess.HasExited) { throw "Web app exited with code $($webProcess.ExitCode). Review output above." }
            Write-Host 'Waiting for the app to connect to SQL Server and start...'
            Start-Sleep -Seconds 3
        }
        if (-not (Test-AppReady $readyUri)) { throw 'The app did not become healthy within 2 minutes. Review output above.' }

        Write-Stage 'Vigil is running'
        Write-Host 'Health check passed: http://localhost:5135/health' -ForegroundColor Green
        Write-Host 'Opening http://localhost:5135. Leave this window open to keep Vigil running.' -ForegroundColor Green
        Start-Process 'http://localhost:5135/account/login'
        Wait-Process -Id $webProcess.Id
        Write-Host 'The Vigil web process has stopped.' -ForegroundColor Yellow
    }
}
catch {
    Write-Host "`nSTARTUP FAILED: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host 'The window will stay open so you can read the error. Fix the issue above and rerun Start-Vigil.bat.' -ForegroundColor Yellow
}
