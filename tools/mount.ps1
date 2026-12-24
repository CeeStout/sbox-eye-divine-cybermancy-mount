# Builds, installs or removes the E.Y.E. mount for an installed copy of s&box. Used by the .bat files.
#   Build:     compiles the project with s&box's own ProjectBuild.exe into build\EYE, with the map thumbnails in Assets\eye_thumbs
#   Install:   copies EYE\ (release zip) or build\EYE (clone) into <s&box>\mounts\EYE
#   Uninstall: removes <s&box>\mounts\EYE
#   Package:   zips build\EYE with the install scripts into dist\ for a GitHub release (run Build first)
param(
	[Parameter( Mandatory )][ValidateSet( 'Build', 'Install', 'Uninstall', 'Package' )][string] $Action,
	[string] $Version = 'dev',
	[string] $SboxPath,
	# Skip the "s&box is running" check, for testing against a folder that isn't the running install.
	[switch] $IgnoreRunning
)
$ErrorActionPreference = 'Stop'
trap { Write-Host $_.Exception.Message -ForegroundColor Red; exit 1 }
$root = Split-Path -Parent $PSScriptRoot
$folder = 'EYE'

function Find-Sbox {
	if ( $SboxPath ) {
		if ( -not ( Test-Path ( Join-Path $SboxPath 'sbox.exe' ) ) ) { throw "$SboxPath isn't an s&box folder (no sbox.exe in it)." }
		return $SboxPath
	}
	$steam = $null
	foreach ( $key in 'HKCU:\Software\Valve\Steam', 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam', 'HKLM:\SOFTWARE\Valve\Steam' ) {
		$p = Get-ItemProperty -Path $key -ErrorAction SilentlyContinue
		if ( $p.SteamPath ) { $steam = $p.SteamPath; break }
		if ( $p.InstallPath ) { $steam = $p.InstallPath; break }
	}
	$libraries = @()
	if ( $steam ) {
		$libraries += $steam
		$vdf = Join-Path $steam 'steamapps\libraryfolders.vdf'
		if ( Test-Path $vdf ) {
			foreach ( $m in [regex]::Matches( ( Get-Content $vdf -Raw ), '"path"\s+"([^"]+)"' ) ) { $libraries += $m.Groups[1].Value -replace '\\\\', '\' }
		}
	}
	$libraries += 'C:\Program Files (x86)\Steam'
	foreach ( $lib in $libraries | Select-Object -Unique ) {
		$candidate = Join-Path $lib 'steamapps\common\sbox'
		if ( Test-Path ( Join-Path $candidate 'sbox.exe' ) ) { return $candidate }
	}
	throw "Couldn't find s&box. Run again with its folder, e.g.  Install.bat ""D:\SteamLibrary\steamapps\common\sbox"""
}

function Assert-Closed {
	if ( -not $IgnoreRunning -and ( Get-Process -Name 'sbox', 'sbox-dev', 'sbox-server' -ErrorAction SilentlyContinue ) ) {
		throw 's&box is running and locks the mount. Close s&box (and its editor), then try again.'
	}
}

if ( $Action -eq 'Package' ) {
	$built = Join-Path $root "build\$folder\package.local.eye.dll"
	if ( -not ( Test-Path $built ) ) { throw 'Run Build.bat first.' }
	$stage = Join-Path $root 'dist\stage'
	if ( Test-Path $stage ) { Remove-Item $stage -Recurse -Force }
	New-Item -ItemType Directory -Force -Path ( Join-Path $stage $folder ), ( Join-Path $stage 'tools' ) | Out-Null
	Copy-Item $built ( Join-Path $stage $folder )
	$assets = Join-Path $root "build\$folder\Assets"
	if ( Test-Path $assets ) { Copy-Item $assets ( Join-Path $stage $folder ) -Recurse }
	Copy-Item ( Join-Path $root 'tools\mount.ps1' ) ( Join-Path $stage 'tools' )
	foreach ( $f in 'Install.bat', 'Uninstall.bat', 'README.md', 'LICENSE' ) { Copy-Item ( Join-Path $root $f ) $stage }
	$zip = Join-Path $root "dist\sbox-eye-divine-cybermancy-mount-$Version.zip"
	if ( Test-Path $zip ) { Remove-Item $zip -Force }
	Compress-Archive -Path ( Join-Path $stage '*' ) -DestinationPath $zip
	Remove-Item $stage -Recurse -Force
	Write-Host "Packaged $zip"
	exit 0
}

$sbox = Find-Sbox
$target = Join-Path $sbox "mounts\$folder"
switch ( $Action ) {
	'Build' {
		$exe = Join-Path $sbox 'bin\managed\ProjectBuild.exe'
		if ( -not ( Test-Path $exe ) ) { throw "ProjectBuild.exe wasn't found in $sbox\bin\managed." }
		$out = Join-Path $root "build\$folder"
		if ( Test-Path $out ) { Remove-Item $out -Recurse -Force }
		New-Item -ItemType Directory -Force -Path $out | Out-Null
		Push-Location $sbox
		try { & $exe --project ( Join-Path $root '.sbproj' ) --out $out } finally { Pop-Location }
		if ( -not ( Test-Path ( Join-Path $out 'package.local.eye.dll' ) ) ) { throw 'The build produced no package.local.eye.dll. See the errors above.' }
		# Map pictures for maps the game ships none for. s&box mounts an installed mount's Assets folder; the mount
		# loads them from eye_thumbs there.
		$thumbs = Join-Path $root 'Mounts\eye\thumbs'
		if ( Test-Path $thumbs ) {
			$dest = Join-Path $out 'Assets\eye_thumbs'
			New-Item -ItemType Directory -Force -Path $dest | Out-Null
			Copy-Item -Path ( Join-Path $thumbs '*' ) -Destination $dest -Recurse -Force
		}
		Write-Host "Built $out\package.local.eye.dll"
	}
	'Install' {
		Assert-Closed
		$source = @( ( Join-Path $root $folder ), ( Join-Path $root "build\$folder" ) ) |
			Where-Object { Test-Path ( Join-Path $_ 'package.local.eye.dll' ) } | Select-Object -First 1
		if ( -not $source ) { throw "No built mount next to this script. Download a release zip, or run Build.bat first." }
		if ( Test-Path $target ) { Remove-Item $target -Recurse -Force }
		New-Item -ItemType Directory -Force -Path $target | Out-Null
		Copy-Item -Path ( Join-Path $source '*' ) -Destination $target -Recurse -Force
		Write-Host "Installed to $target"
		Write-Host 'Start s&box. With E.Y.E.: Divine Cybermancy installed, the mount turns on by itself (see the mount list).'
	}
	'Uninstall' {
		Assert-Closed
		if ( Test-Path $target ) { Remove-Item $target -Recurse -Force; Write-Host "Removed $target" }
		else { Write-Host "Nothing to remove: $target doesn't exist." }
	}
}
