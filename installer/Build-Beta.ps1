param([string]$Compiler)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if (!$Compiler) {
    $Compiler = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe") |
        Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}
if (!$Compiler) { throw 'Instale o Inno Setup 6 ou indique o caminho de ISCC.exe com -Compiler.' }
$project = Join-Path $root 'NaturalLifeWallpaper.csproj'
$version = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version
$payload = Join-Path $root ('obj\beta-' + [guid]::NewGuid().ToString('N'))
$cache = Join-Path $root 'obj\beta-tools'
New-Item -ItemType Directory -Force $cache | Out-Null
function Get-VerifiedFile($Name, $Url, $Hash) {
    $file = Join-Path $cache $Name
    if (!(Test-Path $file) -or (Get-FileHash $file).Hash -ne $Hash) {
        Invoke-WebRequest -UseBasicParsing $Url -OutFile $file
    }
    if ((Get-FileHash $file).Hash -ne $Hash) { throw "Hash inválido para $Name" }
    return $file
}
dotnet publish $project -c Release -r win-x64 --self-contained true -p:DebugType=None -o $payload
if ($LASTEXITCODE) { throw 'Falha na publicação do aplicativo.' }
$yt = Get-VerifiedFile 'yt-dlp-2026.11.23.exe' 'https://github.com/yt-dlp/yt-dlp/releases/download/2026.11.23/yt-dlp.exe' '622ed48023cac1daa52a3bf3a6ac38f03514de214b5f0fa069389fd0f6d17e5c'
Copy-Item $yt (Join-Path $payload 'yt-dlp.exe')
$deno = Get-VerifiedFile 'deno-2.9.9.zip' 'https://github.com/denoland/deno/releases/download/v2.9.9/deno-x86_64-pc-windows-msvc.zip' 'efdeb5d780faba02b4af2dddaaae6b360c188f97f0e43774df56e0240b7aeade'
Expand-Archive $deno $payload -Force
$notices = Join-Path $payload 'Licenses'
New-Item -ItemType Directory -Force $notices | Out-Null
foreach ($entry in @{
    'mpv.txt' = 'https://raw.githubusercontent.com/mpv-player/mpv/bcde6b93c/Copyright'
    'yt-dlp.txt' = 'https://raw.githubusercontent.com/yt-dlp/yt-dlp/2026.11.23/LICENSE'
    'deno.txt' = 'https://raw.githubusercontent.com/denoland/deno/v2.9.9/LICENSE.md'
}.GetEnumerator()) {
    Invoke-WebRequest -UseBasicParsing $entry.Value -OutFile (Join-Path $notices $entry.Key)
}
& $Compiler /Qp "/DPayload=$payload" "/DBetaVersion=$version" (Join-Path $PSScriptRoot 'Beta.iss')
if ($LASTEXITCODE) { throw 'Falha ao compilar o instalador.' }
