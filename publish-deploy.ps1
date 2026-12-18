[CmdletBinding()]
param(
    [ValidateSet('all', 'frontend', 'backend')]
    [string]$Target = 'all',

    [string]$EnvFile = (Join-Path $PSScriptRoot '.env'),

    [switch]$DeployOnly,

    [ValidatePattern('^[a-fA-F0-9]{40}$')]
    [string]$FrontendTag,

    [ValidatePattern('^[a-fA-F0-9]{40}$')]
    [string]$BackendTag,

    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = $PSScriptRoot

function Read-Settings([string]$Path) {
    $settings = @{}
    foreach ($line in Get-Content -LiteralPath $Path) {
        if ($line -match '^\s*(?:#|$)') { continue }
        if ($line -notmatch '^\s*(?:export\s+)?([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*)$') { continue }
        $name = $Matches[1]
        $value = $Matches[2].Trim()
        if ($value.Length -ge 2 -and (
            ($value.StartsWith('"') -and $value.EndsWith('"')) -or
            ($value.StartsWith("'") -and $value.EndsWith("'")))) {
            $value = $value.Substring(1, $value.Length - 2)
        }
        $settings[$name] = $value
    }
    return $settings
}

function Invoke-Checked([string]$Executable, [string[]]$Arguments) {
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Executable failed (exit $LASTEXITCODE)."
    }
}

$settings = Read-Settings $EnvFile
foreach ($key in @('DOCKER_USERNAME', 'VPS_HOST', 'VPS_PORT', 'VPS_USER', 'VPS_PASSWORD', 'VPS_HOSTKEY')) {
    if (!$settings.ContainsKey($key) -or [string]::IsNullOrWhiteSpace($settings[$key])) {
        throw "Missing $key in $EnvFile."
    }
}

$port = 0
if (![int]::TryParse($settings.VPS_PORT, [ref]$port) -or $port -lt 1 -or $port -gt 65535) {
    throw 'VPS_PORT must be between 1 and 65535.'
}
foreach ($key in @('VPS_HOST', 'VPS_USER', 'DOCKER_USERNAME')) {
    $pattern = switch ($key) {
        'VPS_HOST' { '^[A-Za-z0-9][A-Za-z0-9.:-]*$' }
        'VPS_USER' { '^[A-Za-z0-9_][A-Za-z0-9_.-]*$' }
        'DOCKER_USERNAME' { '^[a-z0-9][a-z0-9_-]*$' }
    }
    if ($settings[$key] -cnotmatch $pattern) {
        throw "Invalid $key in $EnvFile."
    }
}

# Accept a standalone fingerprint or the full output of ssh-keygen -lf.
$fingerprints = [regex]::Matches($settings.VPS_HOSTKEY, '(?<!\S)SHA256:[A-Za-z0-9+/]{43}=?(?=\s|$)')
if ($fingerprints.Count -ne 1) {
    throw 'Invalid VPS_HOSTKEY. Provide exactly one SHA256 SSH host key fingerprint.'
}
$settings.VPS_HOSTKEY = $fingerprints[0].Value.TrimEnd('=')

$platform = 'linux/amd64'
if ($settings.ContainsKey('DEPLOY_PLATFORM') -and $settings.DEPLOY_PLATFORM) {
    $platform = $settings.DEPLOY_PLATFORM
}
if ($platform -notin @('linux/amd64', 'linux/arm64')) {
    throw 'DEPLOY_PLATFORM must be linux/amd64 or linux/arm64.'
}

$services = switch ($Target) {
    'all' { 'backend'; 'frontend' }
    'backend' { 'backend' }
    'frontend' { 'frontend' }
}
$tags = @{}
if ($DeployOnly) {
    foreach ($service in $services) {
        $tag = if ($service -eq 'backend') { $BackendTag } else { $FrontendTag }
        if ([string]::IsNullOrWhiteSpace($tag)) {
            throw "An explicit image tag is required for $service in DeployOnly mode."
        }
        $tags[$service] = $tag.ToLowerInvariant()
    }
} else {
    if ($FrontendTag -or $BackendTag) { throw 'Use -DeployOnly with explicit image tags.' }
    $sha = (& git -C $repo rev-parse --verify HEAD)
    if ($LASTEXITCODE -ne 0 -or $sha -notmatch '^[a-f0-9]{40}$') {
        throw 'Could not resolve the current Git commit SHA.'
    }
    foreach ($service in $services) { $tags[$service] = $sha }
}
$sourceDirectories = @($services | ForEach-Object {
    if ($_ -eq 'backend') { 'BackEnd' } else { 'FrontEnd' }
})
if (!$DeployOnly) {
    $pending = & git -C $repo status --porcelain -- @sourceDirectories
    if ($LASTEXITCODE -ne 0) { throw 'Could not read Git status.' }
    if ($pending) { throw 'Commit the selected service source changes before publishing a Git SHA-tagged image.' }
}

$deploymentCommands = if ($Target -eq 'all' -and $tags.backend -eq $tags.frontend) {
    "./deploy.sh all $($tags.backend)"
} else {
    foreach ($service in $services) { "./deploy.sh $service $($tags[$service])" }
}
Write-Host "Release: $Target ($platform)"
foreach ($service in $services) {
    Write-Host "Image: $($settings.DOCKER_USERNAME)/luca-${service}:$($tags[$service])"
}
if ($DryRun) {
    foreach ($command in $deploymentCommands) { Write-Host "Dry run. Remote command: $command" }
    return
}

$plink = Get-Command plink.exe -ErrorAction SilentlyContinue
if (!$plink) {
    $installedPlink = Join-Path $env:ProgramFiles 'PuTTY/plink.exe'
    if (Test-Path -LiteralPath $installedPlink) {
        $plink = Get-Item -LiteralPath $installedPlink
    } else {
        throw 'PuTTY Plink is required for password SSH. Install with: winget install --id PuTTY.PuTTY -e'
    }
}
$plinkPath = if ($plink -is [System.IO.FileInfo]) { $plink.FullName } else { $plink.Source }
Invoke-Checked 'docker' @('info', '--format', '{{.OSType}}')
Invoke-Checked 'docker' @('buildx', 'version')

# The archive contains only committed application sources, keeping the SHA accurate
# even if local ignored files or secrets exist in the working tree.
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$releaseDir = Join-Path $tempRoot ('luca-release-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $releaseDir | Out-Null
try {
    if ($settings.ContainsKey('DOCKERHUB_TOKEN') -and ![string]::IsNullOrWhiteSpace($settings.DOCKERHUB_TOKEN)) {
        $settings.DOCKERHUB_TOKEN | & docker login --username $settings.DOCKER_USERNAME --password-stdin
        if ($LASTEXITCODE -ne 0) { throw 'Docker Hub login failed.' }
    } else {
        Write-Host 'Using existing Docker Hub credentials from Docker Desktop.'
    }

    if (!$DeployOnly) {
        $archive = Join-Path $releaseDir 'source.zip'
        Invoke-Checked 'git' (@('-C', $repo, 'archive', '--format=zip', "--output=$archive", $sha, '--') + $sourceDirectories)
        $source = Join-Path $releaseDir 'source'
        Expand-Archive -LiteralPath $archive -DestinationPath $source
        foreach ($service in $services) {
            $directory = if ($service -eq 'backend') { 'BackEnd' } else { 'FrontEnd' }
            $context = Join-Path $source $directory
            $image = "$($settings.DOCKER_USERNAME)/luca-${service}:$($tags[$service])"
            $arguments = @('buildx', 'build', '--platform', $platform, '--push',
                '--provenance=false', '--sbom=false', '--tag', $image,
                '--file', (Join-Path $context 'Dockerfile.prod'))
            if ($service -eq 'frontend') {
                $arguments += @(
                    '--build-arg', 'NEXT_PUBLIC_SITE_URL=https://lucaloupe.ir',
                    '--build-arg', 'NEXT_PUBLIC_SITE_NAME=Luca Loupe',
                    '--build-arg', 'NEXT_PUBLIC_GOOGLE_SITE_VERIFICATION=5Xmt0Vj5lqBoAhz7VYIZb6tdXeMt2iFpi9z7wUu05ko',
                    '--build-arg', 'INTERNAL_SERVER_SIDE_API_URL=http://backend:8080'
                )
            }
            Invoke-Checked 'docker' ($arguments + $context)
        }
    }
    Write-Host 'Verifying selected image tags on Docker Hub...'
    foreach ($service in $services) {
        $image = "$($settings.DOCKER_USERNAME)/luca-${service}:$($tags[$service])"
        Invoke-Checked 'docker' @('buildx', 'imagetools', 'inspect', $image)
    }

    # Plink reads the password from a temporary file instead of the process command line.
    $passwordFile = Join-Path $releaseDir 'ssh-password'
    [IO.File]::WriteAllText($passwordFile, $settings.VPS_PASSWORD, [Text.UTF8Encoding]::new($false))
    $remoteCommand = @"
set -eu
cd /opt/luca-prod
git fetch --all --prune
git pull --ff-only origin master
sed -i 's/\r$//' deploy.sh
chmod +x deploy.sh
$($deploymentCommands -join "`n")
"@
    $remoteCommand = $remoteCommand.Replace("`r`n", "`n")
    Write-Host 'Images available. Starting VPS deployment...'
    Invoke-Checked $plinkPath @('-ssh', '-batch', '-P', "$port", '-hostkey', $settings.VPS_HOSTKEY,
        '-l', $settings.VPS_USER, '-pwfile', $passwordFile, $settings.VPS_HOST, $remoteCommand)
    Write-Host "Deployment completed: $Target"
}
finally {
    $resolved = [IO.Path]::GetFullPath($releaseDir)
    if ($resolved.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase) -and
        (Split-Path -Leaf $resolved) -match '^luca-release-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
