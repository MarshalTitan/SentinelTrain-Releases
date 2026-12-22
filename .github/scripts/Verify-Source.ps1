$ErrorActionPreference = 'Stop'
$version = (Get-Content release/version.txt -Raw).Trim()
[xml]$props = Get-Content Directory.Build.props -Raw
[xml]$project = Get-Content AutoHuntTrain/SentinelTrain.csproj -Raw
$plugin = Get-Content AutoHuntTrain/SentinelTrain.json -Raw | ConvertFrom-Json
$repo = 'https://github.com/MarshalTitan/SentinelTrain-Releases'
$pins = Get-Content sentinelcore-packages.json -Raw | ConvertFrom-Json
if ($version -notmatch '^\d+\.\d+\.\d+\.\d+$' -or $version -ne $props.Project.PropertyGroup[0].Version) { throw 'Version mismatch' }
if ($plugin.RepoUrl -cne $repo -or $props.Project.PropertyGroup[0].PackageProjectUrl -cne $repo -or
    $props.Project.PropertyGroup[0].RepositoryUrl -cne $repo) { throw 'Canonical public source URL mismatch' }
foreach ($file in 'SentinelTrain.sln','AutoHuntTrain/SentinelTrain.csproj','AutoHuntTrain/packages.lock.json','global.json',
  'LICENSE.md','NOTICE','TRADEMARK.md','THIRD-PARTY-NOTICES.md','notices/ECommons-MIT.txt','notices/SentinelCore-MIT.txt',
  'notices/Glasswork-MIT.txt','AutoHuntTrain/Fonts/OFL-NotoSans.txt','tests/CommunityFollowups/HuntPerformanceTests.cs',
  '.github/scripts/Prepare-SentinelCore.ps1','.github/scripts/Package-Train.ps1','.github/workflows/build.yml') {
    git ls-files --error-unmatch -- $file | Out-Null
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing committed file $file" }
}
if ($pins.commit -notmatch '^[0-9a-f]{40}$' -or $pins.release -notmatch '^v\d+\.\d+\.\d+\.\d+$' -or $pins.packages.Count -ne 2) {
    throw 'Invalid SentinelCore source pins'
}
foreach ($package in $pins.packages) {
    $dep = @($project.SelectNodes('//PackageReference') | Where-Object Include -CEQ $package.id)
    if ($dep.Count -ne 1 -or $dep[0].Version -cne "[$($pins.version)]" -or $package.sha256 -notmatch '^[0-9a-f]{64}$') {
        throw "Invalid dependency pin $($package.id)"
    }
}
$sub = git rev-parse HEAD:ECommons
if ($LASTEXITCODE -or $sub -notmatch '^[0-9a-f]{40}$' -or (git -C ECommons rev-parse HEAD) -cne $sub) { throw 'Pinned ECommons checkout missing' }
if ($env:GITHUB_SHA -and (git rev-parse HEAD) -cne $env:GITHUB_SHA) { throw 'Wrong release revision' }
if (git status --porcelain --untracked-files=no) { throw 'Committed inputs changed before build' }
Write-Host "Verified public source inputs, project metadata and submodule for $version"
