<#
.SYNOPSIS
    Copies the built mod into the game's Mods folder.

.DESCRIPTION
    The game reads mods from Documents\My Games\Torpedia\Mods, one folder each. This copies mod\ there as
    AutoReroll and overwrites the older files, then says what is left to do in the game. It changes nothing
    else: the mod list is the game's own.

    Run build.cmd first.
#>

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
$source = Join-Path $root 'mod'
if (-not (Test-Path (Join-Path $source 'Code\AutoReroll.dll'))) {
    throw 'mod\Code\AutoReroll.dll is not built. Run build.cmd first.'
}
$mods = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'My Games\Torpedia\Mods'
$target = Join-Path $mods 'AutoReroll'

robocopy $source $target /E /R:1 /W:1 /NJH /NJS /NDL /NFL /NP | Out-Null
if ($LASTEXITCODE -ge 8) {
    throw "The files could not be copied to '$target'. Close the game, which holds the DLL while it runs, and run this again."
}
Write-Host "Copied the mod to $target."
Write-Host 'Then, in the game: enable Auto Reroll in the mod list if it is off, and restart the game with TorpediaML.exe.'
exit 0
