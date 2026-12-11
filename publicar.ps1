<#
    Gera uma versão portátil do Dock.

    Por padrão a publicação é feita em PASTA (vários arquivos, executável comum),
    que costuma ser menos sinalizada por antivírus. Use -Unico para gerar um
    único .exe autoextraível.

    Uso:
        .\publicar.ps1                 # pasta publish\win-x64
        .\publicar.ps1 -Unico          # um único Dock.exe
        .\publicar.ps1 -Atalho         # também cria um atalho na área de trabalho
        .\publicar.ps1 -Runtime win-arm64
#>

[CmdletBinding()]
param(
    [string]$Runtime = 'win-x64',
    [string]$Output = '',
    [switch]$Unico,
    [switch]$Atalho
)

$ErrorActionPreference = 'Stop'

# Garante acentos corretos no console (Windows PowerShell 5.1 usa a pagina de codigo local).
try { [Console]::OutputEncoding = [System.Text.Encoding]::UTF8 } catch { }

$raiz = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Output)) {
    $Output = Join-Path $raiz "publish\$Runtime"
}

$argumentos = @(
    'publish', '.\Dock.csproj',
    '-c', 'Release',
    '-r', $Runtime,
    '--self-contained', 'true',
    '-p:DebugType=None',
    '-p:DebugSymbols=false',
    '-p:SatelliteResourceLanguages=pt-BR',
    '-o', $Output
)

if ($Unico) {
    $argumentos += @(
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true'
    )
}

Push-Location $raiz
try {
    $modo = if ($Unico) { 'arquivo único' } else { 'pasta' }
    Write-Host "Publicando Dock para $Runtime ($modo)..." -ForegroundColor Cyan

    & dotnet @argumentos

    if ($LASTEXITCODE -ne 0) {
        throw "Falha na publicação (código $LASTEXITCODE)."
    }

    $exe = Join-Path $Output 'Dock.exe'
    if (-not (Test-Path $exe)) {
        throw "O executável não foi gerado em $exe."
    }

    $tamanho = [Math]::Round((Get-Item $exe).Length / 1MB, 1)
    Write-Host ""
    Write-Host "Pronto: $exe ($tamanho MB)" -ForegroundColor Green

    if (-not $Unico) {
        Write-Host "Mantenha todos os arquivos da pasta juntos ao mover o Dock." -ForegroundColor Gray
    }

    if ($Atalho) {
        $desktop = [Environment]::GetFolderPath('Desktop')
        $atalho = Join-Path $desktop 'Dock.lnk'
        $shell = New-Object -ComObject WScript.Shell
        $link = $shell.CreateShortcut($atalho)
        $link.TargetPath = $exe
        $link.WorkingDirectory = $Output
        $link.IconLocation = "$exe,0"
        $link.Description = 'Dock estilo macOS para Windows'
        $link.Save()
        Write-Host "Atalho criado em $atalho" -ForegroundColor Green
    }

    Write-Host ""
    Write-Host "Para usar: execute Dock.exe. Para iniciar com o Windows, ative" -ForegroundColor Gray
    Write-Host "a opção correspondente nas configurações do dock." -ForegroundColor Gray
}
finally {
    Pop-Location
}
