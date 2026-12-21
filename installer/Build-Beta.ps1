param([string]$Compiler, [string]$LocalNotices, [switch]$Windows11Only)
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
$vulkanArchiveName = 'VulkanRT-X64-1.4.363.0-Components'
$vulkanArchive = Get-VerifiedFile "$vulkanArchiveName.zip" 'https://sdk.lunarg.com/sdk/download/1.4.363.0/windows/vulkan-runtime-components.zip' 'a25a927aa8b9f0371048f1861cf88ac3b9bc9b1fb332c42d897c8ab32695769a'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$vulkanZip = [IO.Compression.ZipFile]::OpenRead($vulkanArchive)
try {
    # libmpv imports the Vulkan loader even when playback uses Direct3D or software.
    $loader = $vulkanZip.GetEntry("$vulkanArchiveName/x64/vulkan-1.dll")
    $license = $vulkanZip.GetEntry("$vulkanArchiveName/VulkanRT-License.txt")
    if (!$loader -or !$license) { throw 'Pacote Vulkan sem DLL x64 ou licença.' }
    [IO.Compression.ZipFileExtensions]::ExtractToFile($loader, (Join-Path $payload 'vulkan-1.dll'), $true)
    [IO.Compression.ZipFileExtensions]::ExtractToFile($license, (Join-Path $notices 'vulkan.txt'), $true)
}
finally { $vulkanZip.Dispose() }
foreach ($entry in @{
    'mpv.txt' = 'https://raw.githubusercontent.com/mpv-player/mpv/bcde6b93c/Copyright'
    'yt-dlp.txt' = 'https://raw.githubusercontent.com/yt-dlp/yt-dlp/2026.11.23/LICENSE'
    'deno.txt' = 'https://raw.githubusercontent.com/denoland/deno/v2.9.9/LICENSE.md'
}.GetEnumerator()) {
    if ($LocalNotices) {
        Copy-Item -LiteralPath (Join-Path $LocalNotices $entry.Key) -Destination (Join-Path $notices $entry.Key)
    } else {
        Invoke-WebRequest -UseBasicParsing $entry.Value -OutFile (Join-Path $notices $entry.Key)
    }
}
if (!$Windows11Only) {
    & $Compiler /Q "/DPayload=$payload" "/DBetaVersion=$version" /DMinimumWindows=10.0.19045 /DWindowsTarget=win10 /DWindows10Only (Join-Path $PSScriptRoot 'Beta.iss')
    if ($LASTEXITCODE) { throw 'Falha no instalador Windows 10.' }
}
& $Compiler /Q "/DPayload=$payload" "/DBetaVersion=$version" /DMinimumWindows=10.0.22000 /DWindowsTarget=win11 (Join-Path $PSScriptRoot 'Beta.iss')
if ($LASTEXITCODE) { throw 'Falha ao compilar o instalador.' }
