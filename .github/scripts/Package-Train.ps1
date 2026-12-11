param([Parameter(Mandatory)][string]$ArtifactsDirectory)
$ErrorActionPreference = 'Stop'
$version = (Get-Content -LiteralPath release/version.txt -Raw).Trim()
$manifestFile = @(Get-ChildItem -Path AutoHuntTrain/bin/Release -Recurse -Filter SentinelTrain.dll)
if ($manifestFile.Count -ne 1) { throw 'Expected exactly one release assembly' }
$bin = $manifestFile[0].DirectoryName
$stage = Join-Path $env:RUNNER_TEMP 'SentinelTrain-package'
$source = Join-Path $env:RUNNER_TEMP 'SentinelTrain-source'
foreach ($path in $stage,$source,$ArtifactsDirectory) { New-Item -ItemType Directory -Path $path -Force | Out-Null }
$files = @('SentinelTrain.dll','SentinelTrain.json','SentinelTrain.deps.json','ECommons.dll','Glasswork.dll','Glasswork.Backend.dll',
  'Glasswork.Glass.dll','Glasswork.Dalamud.dll','SentinelCore.dll','SentinelCore.UI.dll')
foreach ($name in $files) { Copy-Item -LiteralPath (Join-Path $bin $name) -Destination $stage }
foreach ($path in 'Images','Fonts','Localization') { Copy-Item -LiteralPath (Join-Path $bin $path) -Destination $stage -Recurse }
foreach ($path in 'LICENSE.md','NOTICE','TRADEMARK.md','THIRD-PARTY-NOTICES.md','README.md','notices') {
  Copy-Item -LiteralPath $path -Destination $stage -Recurse
}
$package = Get-Content (Join-Path $stage 'SentinelTrain.json') -Raw | ConvertFrom-Json
$catalog = @(Get-Content repo.json -Raw | ConvertFrom-Json)[0]
if ($package.InternalName -ne 'SentinelTrain' -or $package.AssemblyVersion -ne $version -or $package.DalamudApiLevel -ne 15) { throw 'Plugin identity mismatch' }
if ([version]$catalog.AssemblyVersion -gt [version]$version) { throw 'Package version is older than the published catalog' }
foreach ($name in 'Name','Author','InternalName','DalamudApiLevel') {
  if ($package.$name -ne $catalog.$name) { throw "Catalog differs from package for $name" }
}
foreach ($path in 'Images/Icon.png','Fonts/NotoSans-Medium-Latin.ttf','Fonts/OFL-NotoSans.txt','Localization/en.json','notices/Glasswork-MIT.txt') {
  if (!(Test-Path -LiteralPath (Join-Path $stage $path) -PathType Leaf)) { throw "Missing $path" }
}
$zip = Join-Path $ArtifactsDirectory 'SentinelTrain.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($stage,$zip,[IO.Compression.CompressionLevel]::Optimal,$false)
$verified = [IO.Compression.ZipFile]::OpenRead($zip)
try {
  $names = @($verified.Entries | ForEach-Object { $_.FullName.Replace('\','/') })
  foreach ($name in $files) { if ($name -cnotin $names) { throw "Missing archive entry $name" } }
  foreach ($name in $names) { if ($name.EndsWith('.dll') -and $name -cnotin $files) { throw "Unexpected binary $name" } }
} finally { $verified.Dispose() }

# Include sources of the exact submodule and all bundled shared components with the plugin source.
function Export-Source([string]$Checkout, [string]$Revision, [string]$Destination) {
  $archive = Join-Path $env:RUNNER_TEMP ('tree-' + [Guid]::NewGuid().ToString('N') + '.zip')
  git -C $Checkout archive --format=zip -o $archive $Revision
  if ($LASTEXITCODE) { throw "Cannot archive $Revision" }
  Expand-Archive -LiteralPath $archive -DestinationPath $Destination -Force
}
Export-Source '.' $env:GITHUB_SHA $source
Export-Source 'ECommons' '26d30b9ec14c3d3c18e335a9e4c7a5421dd134db' (Join-Path $source 'ECommons')
$core = Join-Path $env:RUNNER_TEMP 'release-core'
$glass = Join-Path $env:RUNNER_TEMP 'release-glasswork'
git clone --quiet --depth=1 --branch v0.4.1.7 https://github.com/MarshalTitan/SentinelCore.git $core
if ($LASTEXITCODE -or (git -C $core rev-parse HEAD) -ne 'ae9a8dbc859c1d58c996b30b0159545e210028b9') { throw 'Core source mismatch' }
git clone --quiet --depth=1 --branch v0.1.0-beta.3 https://gitlab.com/grindless/ffxiv-glasswork.git $glass
if ($LASTEXITCODE -or (git -C $glass rev-parse HEAD) -ne '77d598d25231d914fe26b603215eb64f6f78679e') { throw 'Glasswork source mismatch' }
Export-Source $core HEAD (Join-Path $source 'third_party_sources/SentinelCore')
Export-Source $glass HEAD (Join-Path $source 'third_party_sources/Glasswork')
$srcZip = Join-Path $ArtifactsDirectory "SentinelTrain-$version-source.zip"
# ZipFile includes dot-directories containing the build scripts.
[IO.Compression.ZipFile]::CreateFromDirectory($source,$srcZip,[IO.Compression.CompressionLevel]::Optimal,$false)
foreach ($archive in $zip,$srcZip) { Get-FileHash $archive -Algorithm SHA256 }
