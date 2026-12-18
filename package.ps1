$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $stage = Join-Path $PSScriptRoot 'publish/win-x64'
    dotnet publish MicCheck.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o $stage
    if ($LASTEXITCODE) { throw 'Publish failed' }
    $root = Split-Path (Get-Command dotnet).Source
    Copy-Item "$root/LICENSE.txt" "$stage/DOTNET-LICENSE.txt"
    Copy-Item "$root/ThirdPartyNotices.txt" "$stage/DOTNET-NOTICES.txt"
    Copy-Item LICENSE,NAudio-LICENSE.txt,README.md $stage
    $files = 'MicCheck.exe','LICENSE','README.md','NAudio-LICENSE.txt','DOTNET-LICENSE.txt','DOTNET-NOTICES.txt' |
        ForEach-Object { Join-Path $stage $_ }
    $archive = 'publish/MicCheck-win-x64.zip'
    Compress-Archive -LiteralPath $files -DestinationPath $archive -Force
    $hash = (Get-FileHash $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  MicCheck-win-x64.zip" | Set-Content "$archive.sha256" -Encoding ascii
} finally {
    Pop-Location
}
