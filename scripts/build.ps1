<#
.SYNOPSIS
    Builds the mod: mod\Code\AutoReroll.dll and dist\autoroll-<version>.zip.

.DESCRIPTION
    TorpediaML's modding guide asks for the .NET 10 SDK. This script needs none: it compiles the sources with the C#
    compiler of whatever .NET SDK is installed, against the game's assemblies, which TorpediaML.exe extracts into
    refs\, and against the assemblies of the installed .NET 10 runtime. With the .NET 10 SDK installed,
    `dotnet build` builds the same DLL through AutoReroll.csproj, but packs nothing.

    The zip is what players download and what TorpediaML installs as an update. It is named after the mod's id and
    version, as TorpediaML looks for it, and holds one AutoReroll folder with mod.toml, Code and LICENSE.

    Run this again after each update of the game or of TorpediaML, then install.cmd.

.PARAMETER GameDir
    The folder that holds TorpediaML.exe and Torpedia.exe. When left out, the usual places are searched.

.PARAMETER RefsDir
    Where the game's extracted assemblies are kept, shared by every mod project: the default is ..\Utils\refs.
    Give another folder to keep a project's refs to itself.

.PARAMETER Check
    After the build, loads the DLL the way TorpediaML does, in a plain .NET process without the game, and checks
    that its hooks go in, that its roll estimate matches the game's own generator, and that the game and TorpediaML
    accept mod.toml and the zip.

.EXAMPLE
    scripts\build.cmd

.EXAMPLE
    scripts\build.cmd -Check -GameDir "C:\Program Files\Ahwoo\Games\Torpedia"
#>
param(
    [string]$GameDir,
    [string]$RefsDir,
    [switch]$Check
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
# The extracted assemblies serve every mod project, so they live in Utils\refs beside the projects, not in one of
# them. This script refreshes them from the game at every build.
$refs = if ($RefsDir) { $RefsDir } else { Join-Path (Split-Path $root -Parent) 'Utils\refs' }
$obj = Join-Path $root 'obj'
$out = Join-Path $obj 'out'
$mod = Join-Path $root 'mod'
$dist = Join-Path $root 'dist'
$assembly = 'AutoReroll'
$modId = 'autoroll'
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Find-GameDir {
    if ($GameDir) {
        $loader = Join-Path $GameDir 'TorpediaML.exe'
        if (-not (Test-Path $loader)) {
            throw "There is no TorpediaML.exe in '$GameDir'. Name the folder that holds it and Torpedia.exe."
        }
        return (Resolve-Path $GameDir).Path
    }
    $candidates = @()
    foreach ($base in @($env:ProgramFiles, ${env:ProgramFiles(x86)})) {
        if ($base) {
            $candidates += (Join-Path $base 'Ahwoo\Games\Torpedia')
        }
    }
    $steam = Get-ItemProperty -Path 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue
    if ($steam -and ($steam.PSObject.Properties['SteamPath'])) {
        $candidates += (Join-Path $steam.SteamPath 'steamapps\common\Torpedia')
    }
    foreach ($candidate in $candidates) {
        if (Test-Path (Join-Path $candidate 'TorpediaML.exe')) {
            return $candidate
        }
    }
    throw "TorpediaML.exe was not found in the usual places. Name its folder: build.cmd -GameDir '<folder>'"
}

function Find-DotnetRoot {
    if ($env:DOTNET_ROOT -and (Test-Path (Join-Path $env:DOTNET_ROOT 'dotnet.exe'))) {
        return $env:DOTNET_ROOT
    }
    $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $dotnet) {
        throw 'dotnet was not found. Install a .NET SDK, any version, or start the build from a shell that has dotnet on its path.'
    }
    return (Split-Path $dotnet.Source -Parent)
}

function Find-Compiler($dotnetRoot) {
    $sdks = Join-Path $dotnetRoot 'sdk'
    $versions = Get-ChildItem $sdks -Directory | Where-Object { $_.Name -match '^\d+\.\d+\.\d+$' } |
        Sort-Object { [version]$_.Name } -Descending
    foreach ($sdk in $versions) {
        $compiler = Join-Path $sdk.FullName 'Roslyn\bincore\csc.dll'
        if (Test-Path $compiler) {
            return $compiler
        }
    }
    throw "No .NET SDK with a C# compiler was found in '$sdks'."
}

function Test-ManagedAssembly($path) {
    try {
        [void][System.Reflection.AssemblyName]::GetAssemblyName($path)
        return $true
    }
    catch {
        return $false
    }
}

function Find-FrameworkAssemblies($dotnetRoot, $major) {
    # The reference assemblies, when an SDK for this .NET is installed.
    $packs = Join-Path $dotnetRoot 'packs\Microsoft.NETCore.App.Ref'
    if (Test-Path $packs) {
        $pack = Get-ChildItem $packs -Directory | Where-Object { $_.Name -match "^$major\.\d+\.\d+$" } |
            Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
        if ($pack) {
            $ref = Join-Path $pack.FullName "ref\net$major.0"
            if (Test-Path $ref) {
                return @(Get-ChildItem $ref -Filter *.dll | ForEach-Object { $_.FullName })
            }
        }
    }
    # Otherwise the runtime's own assemblies, which the compiler accepts as well. Native DLLs sit beside them.
    $runtimes = Join-Path $dotnetRoot 'shared\Microsoft.NETCore.App'
    $runtime = Get-ChildItem $runtimes -Directory | Where-Object { $_.Name -match "^$major\.\d+\.\d+$" } |
        Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
    if (-not $runtime) {
        throw "The .NET $major runtime was not found in '$runtimes'. The game needs it, so install it with the game or the .NET runtime installer."
    }
    return @(Get-ChildItem $runtime.FullName -Filter *.dll | Where-Object { Test-ManagedAssembly $_.FullName } |
        ForEach-Object { $_.FullName })
}

function Write-Lines($path, $lines) {
    [System.IO.File]::WriteAllLines($path, [string[]]$lines, $utf8)
}

function Invoke-Compiler($compiler, $rsp) {
    # -noconfig must be on the command line: in a response file the compiler skips it with a warning.
    & dotnet $compiler -noconfig "@$rsp"
    if ($LASTEXITCODE -ne 0) {
        throw 'The C# compiler reported errors, see the lines above.'
    }
}

# ---------------------------------------------------------------- build

$gameDir = Find-GameDir
$dotnetRoot = Find-DotnetRoot
$compiler = Find-Compiler $dotnetRoot
$frameworkFiles = Find-FrameworkAssemblies $dotnetRoot 10
if (Test-Path $out) {
    Remove-Item $out -Recurse -Force
}
New-Item -ItemType Directory -Path $out -Force | Out-Null

# 1. What the mod compiles against: the game's assemblies, which TorpediaML.exe copies out of Torpedia.exe, and
#    TorpediaML's own two. Extracted again at every build, so a game update cannot leave stale ones behind.
Write-Host "Extracting the game's assemblies from $gameDir into $refs..."
if (Test-Path $refs) {
    Remove-Item $refs -Recurse -Force
}
New-Item -ItemType Directory -Path $refs | Out-Null
Start-Process -FilePath (Join-Path $gameDir 'TorpediaML.exe') -ArgumentList '--extract-refs', "`"$refs`"" -Wait
Copy-Item (Join-Path $gameDir 'TorpediaML\0Harmony.dll'), (Join-Path $gameDir 'TorpediaML\TorpediaML.Loader.dll') $refs
$gameRefs = @((Join-Path $refs 'Torpedia.dll'), (Join-Path $refs '0Harmony.dll'), (Join-Path $refs 'TorpediaML.Loader.dll'))
foreach ($file in $gameRefs) {
    if (-not (Test-Path $file)) {
        throw "TorpediaML.exe did not extract '$file'. Start the game once with TorpediaML.exe, then run this again."
    }
}

# 2. What the SDK would put into the project by itself.
$toml = Get-Content (Join-Path $mod 'mod.toml') -Raw
$version = [regex]::Match($toml, '(?m)^version\s*=\s*"(\d+\.\d+\.\d+)"').Groups[1].Value
if (-not $version) {
    throw 'mod\mod.toml has no version of the form 1.2.3.'
}
$description = [regex]::Match($toml, '(?m)^description\s*=\s*"([^"]*)"').Groups[1].Value
$info = Join-Path $obj 'AssemblyInfo.g.cs'
Write-Lines $info @(
    'using System.Reflection;',
    'using System.Runtime.Versioning;',
    '',
    '[assembly: TargetFramework(".NETCoreApp,Version=v10.0", FrameworkDisplayName = ".NET 10.0")]',
    "[assembly: AssemblyTitle(`"$assembly`")]",
    "[assembly: AssemblyDescription(`"$description`")]",
    "[assembly: AssemblyVersion(`"$version.0`")]",
    "[assembly: AssemblyFileVersion(`"$version.0`")]",
    "[assembly: AssemblyInformationalVersion(`"$version`")]"
)

# 3. The mod.
$options = @(
    '-nostdlib+', '-langversion:10', '-nullable:enable', '-define:TRACE',
    '-debug:portable', '-optimize+', '-deterministic+', "-pathmap:`"$root=.`""
)
$rsp = Join-Path $obj "$assembly.rsp"
$lines = @('-target:library', "-out:`"$out\$assembly.dll`"") + $options
foreach ($file in ($frameworkFiles + $gameRefs)) {
    $lines += "-r:`"$file`""
}
# The crew screen is drawn with the game's ImGui widgets, which live in the Brutal assemblies beside Torpedia.dll.
foreach ($file in (Get-ChildItem $refs -Filter 'Brutal.*.dll')) {
    $lines += "-r:`"$($file.FullName)`""
}
foreach ($source in (Get-ChildItem (Join-Path $root 'src') -Filter *.cs -Recurse | Sort-Object FullName)) {
    $lines += "`"$($source.FullName)`""
}
$lines += "`"$info`""
Write-Lines $rsp $lines
Write-Host "Compiling with $compiler..."
Invoke-Compiler $compiler $rsp

# 4. The mod folder: the DLL, and the license beside mod.toml, as the forum's mod release rules ask. install.cmd
#    copies this folder into the game.
$code = Join-Path $mod 'Code'
New-Item -ItemType Directory -Path $code -Force | Out-Null
Copy-Item (Join-Path $out "$assembly.dll"), (Join-Path $out "$assembly.pdb") $code -Force
Copy-Item (Join-Path $root 'LICENSE') $mod -Force
$gameVersion = [System.Reflection.AssemblyName]::GetAssemblyName($gameRefs[0]).Version
$loaderVersion = [System.Reflection.AssemblyName]::GetAssemblyName($gameRefs[2]).Version
Write-Host "Built mod\Code\$assembly.dll $version against Torpedia $gameVersion and TorpediaML $loaderVersion."

# 5. The release zip: <mod id>-<version>.zip, holding one AutoReroll folder. TorpediaML downloads it by this
#    name and installs it from this layout, and a player unzips the folder into the Mods folder as it is.
$zip = Join-Path $dist "$modId-$version.zip"
if (Test-Path $zip) {
    Remove-Item $zip -Force
}
New-Item -ItemType Directory -Path $dist -Force | Out-Null
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::Open($zip, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    # Entry names with forward slashes, so that every unzipper reads the folders.
    foreach ($file in (Get-ChildItem $mod -Recurse -File | Sort-Object FullName)) {
        $name = "$assembly/" + $file.FullName.Substring($mod.Length + 1).Replace('\', '/')
        [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $name,
            [System.IO.Compression.CompressionLevel]::Optimal)
    }
}
finally {
    $archive.Dispose()
}
Write-Host "Packed dist\$modId-$version.zip."

# ---------------------------------------------------------------- check

if (-not $Check) {
    return
}

Write-Host ''
Write-Host 'Checking the DLL, mod.toml and the zip against the game''s assemblies, without starting the game...'
$bin = Join-Path $obj 'check'
New-Item -ItemType Directory -Path $bin -Force | Out-Null
$info = Join-Path $obj 'CheckAssemblyInfo.g.cs'
Write-Lines $info @(
    'using System.Runtime.Versioning;',
    '',
    '[assembly: TargetFramework(".NETCoreApp,Version=v10.0", FrameworkDisplayName = ".NET 10.0")]'
)
$rsp = Join-Path $obj 'Check.rsp'
# The check parses mod.toml with the game's TOML library and calls the mod's estimate math directly, so it
# compiles against the built DLL as well.
$lines = @('-target:exe', "-out:`"$bin\Check.dll`"") + $options
foreach ($file in ($frameworkFiles + $gameRefs + @(Join-Path $refs 'Tomlet.dll') + @(Join-Path $code "$assembly.dll"))) {
    $lines += "-r:`"$file`""
}
$lines += "`"$(Join-Path $root 'check\Check.cs')`""
$lines += "`"$info`""
Write-Lines $rsp $lines
Invoke-Compiler $compiler $rsp
Copy-Item (Join-Path $root 'check\Check.runtimeconfig.json') $bin -Force

$scratch = Join-Path $obj 'check-run'
if (Test-Path $scratch) {
    Remove-Item $scratch -Recurse -Force
}
New-Item -ItemType Directory -Path $scratch | Out-Null
& dotnet (Join-Path $bin 'Check.dll') $refs (Join-Path $gameDir 'TorpediaML') $mod $scratch (Join-Path $gameDir 'Content\Core\Data') $zip
if ($LASTEXITCODE -ne 0) {
    throw 'The check failed, see the lines above.'
}
Write-Host 'The check passed.'
