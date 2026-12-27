<#
.SYNOPSIS
    Builds and checks the mod, then publishes it as a GitHub release that TorpediaML offers as an update.

.DESCRIPTION
    Runs build.cmd -Check first, so the zip that is released is the one that passed.

    Then, in the form TorpediaML finds an update in: the commit is tagged with the version from mod.toml, the tag is
    pushed, and the GitHub release is created with dist\autoroll-<version>.zip attached. TorpediaML reads that tag
    from the repository named in mod.toml, and downloads the zip by that name.

    The release is built from what is committed, so the working tree must be clean and the branch pushed. The
    release notes are the version's section of CHANGELOG.md, which is where players read what changed.

.PARAMETER NotesFile
    The release notes. When left out, the section headed "## [<version>]" in CHANGELOG.md is used.

.EXAMPLE
    scripts\release.cmd
#>
param(
    [string]$NotesFile
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
$mod = Join-Path $root 'mod'
$dist = Join-Path $root 'dist'

& (Join-Path $PSScriptRoot 'build.ps1') -Check

$toml = Get-Content (Join-Path $mod 'mod.toml') -Raw
$version = [regex]::Match($toml, '(?m)^version\s*=\s*"(\d+\.\d+\.\d+)"').Groups[1].Value
$url = [regex]::Match($toml, '(?m)^url\s*=\s*"(https://github\.com/[^"/]+/[^"/]+)"').Groups[1].Value
if (-not $version -or -not $url) {
    throw 'mod\mod.toml names no version or no url in [torpediaml.github]. Uncomment that table when the repository exists.'
}
$zip = Join-Path $dist "autoroll-$version.zip"
if (-not (Test-Path $zip)) {
    throw "$zip was not built."
}
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
    throw 'The GitHub CLI, gh, was not found. Install it and run "gh auth login", or release by hand: see the README.'
}
# Nothing waits for someone to type an answer.
$env:GIT_TERMINAL_PROMPT = '0'
$env:GH_PROMPT_DISABLED = '1'
# git and gh sign in with the same GitHub account, so gh answers git's question for credentials. The empty helper
# comes first to clear a configured one, which might wait for someone to type.
$credentials = @('-c', 'credential.helper=', '-c', 'credential.helper=!gh auth git-credential')

# ---------------------------------------------------------------- the commit that is released

Push-Location $root
try {
    $status = git status --porcelain
    if ($LASTEXITCODE -ne 0) {
        throw 'git did not answer. Is this folder a repository with a GitHub remote?'
    }
    if ($status) {
        throw "The working tree has changes, and the release would not be what is built from them. Commit or undo first:`n$status"
    }
    $branch = git rev-parse --abbrev-ref HEAD
    $local = git rev-parse HEAD
    git @credentials fetch --quiet origin
    if ($LASTEXITCODE -ne 0) {
        throw 'origin could not be reached.'
    }
    $remote = git rev-parse "origin/$branch"
    if ($local -ne $remote) {
        throw "The $branch branch is not pushed, so the tag would point at a commit only this machine has. Push first."
    }
    $existing = git tag --list $version
    if ($existing) {
        throw "Tag $version exists already. Raise the version in mod\mod.toml, say what changed in CHANGELOG.md, and commit both."
    }
}
finally {
    Pop-Location
}

# ---------------------------------------------------------------- the notes

if (-not $NotesFile) {
    $NotesFile = Join-Path $dist "release-notes-$version.md"
    $lines = @(Get-Content (Join-Path $root 'CHANGELOG.md'))
    $start = -1
    $end = $lines.Count
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -notmatch '^## ') {
            continue
        }
        if ($start -lt 0) {
            if ($lines[$i] -match ('^## \[' + [regex]::Escape($version) + '\]')) {
                $start = $i + 1
            }
        }
        else {
            $end = $i
            break
        }
    }
    if ($start -lt 0) {
        throw "CHANGELOG.md has no section headed ## [$version]."
    }
    # The section as it is written, without the empty lines around it.
    $section = @($lines[$start..($end - 1)])
    $first = 0
    while ($first -lt $section.Count -and $section[$first].Trim() -eq '') {
        $first++
    }
    $last = $section.Count - 1
    while ($last -ge $first -and $section[$last].Trim() -eq '') {
        $last--
    }
    if ($last -lt $first) {
        throw "The section ## [$version] of CHANGELOG.md is empty."
    }
    $notes = @($section[$first..$last])
    [System.IO.File]::WriteAllLines($NotesFile, [string[]]$notes, (New-Object System.Text.UTF8Encoding($false)))
}
if (-not (Test-Path $NotesFile) -or (Get-Item $NotesFile).Length -eq 0) {
    throw "The release notes are empty: $NotesFile"
}

# ---------------------------------------------------------------- the release

Push-Location $root
try {
    git tag $version
    if ($LASTEXITCODE -ne 0) {
        throw "The tag $version could not be made."
    }
    git @credentials push origin $version
    if ($LASTEXITCODE -ne 0) {
        throw "The tag $version could not be pushed."
    }
    gh release create $version $zip --title "Auto Reroll $version" --notes-file $NotesFile
    if ($LASTEXITCODE -ne 0) {
        throw "The release $version could not be created. The tag is pushed; finish on $url/releases, attaching $zip."
    }
}
finally {
    Pop-Location
}

Write-Host ''
Write-Host "Released Auto Reroll $version."
Write-Host "  Release page, for the forum: $url/releases/tag/$version"
Write-Host "  Zip, the direct download:    $url/releases/download/$version/autoroll-$version.zip"
Write-Host 'TorpediaML offers it to players who have an older version at the next start of the game.'
