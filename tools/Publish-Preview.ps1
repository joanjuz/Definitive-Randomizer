param(
    [Parameter(Mandatory=$true)][string]$OutputDirectory,
    [string]$Version = '1.1.0-preview.11',
    [ValidateSet('PRIVATE','PUBLIC')][string]$DistributionMode = 'PRIVATE',
    [string]$PublicReleaseCommit
)
$ErrorActionPreference = 'Stop'

# Pure selection/rendering: tests invoke only this function with simulated data, never a PUBLIC publish.
function Get-DistributionMetadata {
    param(
        [ValidateSet('PRIVATE','PUBLIC')][string]$Mode = 'PRIVATE',
        [Parameter(Mandatory=$true)][string]$Version,
        [Parameter(Mandatory=$true)][string]$Revision,
        [Parameter(Mandatory=$true)][string]$NotesText,
        [string]$PublicReleaseCommit
    )
    if ($Revision -cnotmatch '\A[0-9a-f]{40}\z') { throw 'Expected the full source HEAD SHA.' }
    $modeName = $Mode.ToUpperInvariant()
    $isPublic = $modeName -eq 'PUBLIC'
    $confirmedCommit = $null
    if ($isPublic) {
        if ($PublicReleaseCommit -cne $Revision) { throw 'PUBLIC requires -PublicReleaseCommit equal to the full source HEAD SHA.' }
        foreach ($marker in @('@DISTRIBUTION_STATUS@','@DISTRIBUTION_METADATA@','@DISTRIBUTION_WORKFLOW@')) {
            if (-not $NotesText.Contains($marker)) { throw 'PUBLIC requires mode-aware release notes.' }
        }
        $confirmedCommit = $PublicReleaseCommit
        $status = "> **Distribución pública v$Version.** Comprueba la identidad de compilación y los hashes antes de instalar."
        $metadata = 'Modo de distribución: **PUBLIC**. `publicRelease=true`. La confirmación del operador corresponde al commit de compilación indicado en estas notas y en la procedencia.'
        $workflow = 'VERSION.txt y BUILD_PROVENANCE.json identifican el commit de esta distribución. Comprueba el SHA-256 del ZIP y el manifiesto de archivos. La selección de metadatos PUBLIC no crea por sí misma tags ni una release en GitHub.'
    } else {
        if ($PublicReleaseCommit) { throw '-PublicReleaseCommit is only valid with -DistributionMode PUBLIC.' }
        $status = "> **Entrega privada v$Version, todavía no publicada.** Este paquete local de prueba no autoriza tags, integración ni publicación."
        $metadata = 'Modo de distribución: **PRIVATE** (predeterminado). `publicRelease=false`. El paquete permanece privado.'
        $workflow = 'La integración y publicación requieren autorizaciones expresas independientes del propietario. Después de integrar cambios, genera y valida otro paquete desde el HEAD real de main. No renombres un ZIP privado como distribución pública: genera uno nuevo con los metadatos apropiados y autorización expresa.'
    }
    $rendered = $NotesText.Replace('@BUILD_COMMIT@', $Revision).Replace('@DISTRIBUTION_STATUS@', $status).Replace('@DISTRIBUTION_METADATA@', $metadata).Replace('@DISTRIBUTION_WORKFLOW@', $workflow)
    # Older preview notes remain usable for PRIVATE; PUBLIC requires the explicit template above.
    if (-not $NotesText.Contains('@DISTRIBUTION_STATUS@')) { $rendered = $status+"`n`n"+$rendered }
    [pscustomobject]@{ mode=$modeName; publicRelease=$isPublic; publicReleaseCommit=$confirmedCommit; notes=$rendered }
}

# SemVer 2.0: stable or prerelease, with optional build metadata; numeric identifiers have no leading zeroes.
$versionPattern = '\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*))*)?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?\z'
if ($Version -cnotmatch $versionPattern) { throw 'Expected a valid SemVer version (stable or prerelease).' }
$repo = Split-Path $PSScriptRoot -Parent
$notes = Join-Path $repo ("docs/3ds-progressive/RELEASE_"+$Version.Replace('-','_').Replace('preview.','PREVIEW_')+'.md')
if (-not (Test-Path -LiteralPath $notes)) { throw "Missing release notes: $notes" }
$output = [IO.Path]::GetFullPath($OutputDirectory)
$name = "DefinitiveRandomizer-$Version-win-x64"
$stage = Join-Path $output $name
$zip = Join-Path $output ($name+'.zip')
if ((Test-Path -LiteralPath $stage) -or (Test-Path -LiteralPath $zip)) { throw 'Use a new output directory; existing packages are never overwritten.' }
$logs = Join-Path $output 'build-logs'
# Windows PowerShell 5.1 cannot copy or compress paths longer than MAX_PATH; fail before the slow publish.
$maxPath = 259
$deepest = @(& git -C $repo ls-files custom_balance_templates pk3DS.WinForms/Templates | ForEach-Object { 'LegacyBatch/custom_balance_templates/'+(Split-Path $_ -Leaf) } | Sort-Object Length -Descending)[0]
if (($stage.Length+1+$deepest.Length) -gt $maxPath) { throw "Output path too long for Windows PowerShell ($($stage.Length+1+$deepest.Length) > $maxPath characters with $deepest). Use a shorter -OutputDirectory." }
New-Item -ItemType Directory -Path $stage,$logs -Force | Out-Null
Push-Location $repo
try {
    $revision = (& git rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0) { throw 'Could not identify source revision.' }
    if (@(& git status --porcelain).Count) { throw 'Packaging requires a clean source worktree.' }
    [xml]$appProject = Get-Content -LiteralPath (Join-Path $repo '3DS.Progressive.App/3DS.Progressive.App.csproj')
    if ([string]$appProject.Project.PropertyGroup[0].Version -ne $Version) { throw 'Package and WPF project versions must match.' }
    $distribution = Get-DistributionMetadata -Mode $DistributionMode -Version $Version -Revision $revision -NotesText (Get-Content -LiteralPath $notes -Raw -Encoding utf8) -PublicReleaseCommit $PublicReleaseCommit
    foreach ($tool in @('ffmpeg.exe','ffprobe.exe','mobipeg-v2.3-source.tar.gz')) {
        if (-not (Test-Path -LiteralPath (Join-Path $repo "3DS.Progressive.App/Tools/Mobipeg/$tool"))) { throw "Missing Mobipeg dependency: $tool" }
    }
    $videoSource = Join-Path $repo '3DS.Progressive.App/Tools/Mobipeg/mobipeg-v2.3-source.tar.gz'
    if ((Get-FileHash -LiteralPath $videoSource -Algorithm SHA256).Hash -ne '532CAFE82CB0E3136A2677EAA82F615EB2BCAFAB2439C264BDE2CCB22DC1965C') { throw 'Mobipeg source checksum mismatch.' }
    & dotnet publish ./3DS.Progressive.App/3DS.Progressive.App.csproj -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -p:UseAppHost=true -p:PublishSingleFile=false -p:PublishTrimmed=false -p:DebugType=None -p:SatelliteResourceLanguages=en "-p:SourceRevisionId=$revision" -o $stage "-bl:$logs/publish-app-{}.binlog" *> (Join-Path $logs 'publish-app.log')
    if ($LASTEXITCODE -ne 0) { throw "WPF publish failed. See $logs/publish-app.log" }
    & dotnet publish ./pk3DS.WinForms/pk3DS.WinForms.csproj -c Release -r win-x64 --self-contained true -p:UseAppHost=true -p:PublishSingleFile=false -p:PublishTrimmed=false -p:DebugType=None -p:SatelliteResourceLanguages=en "-p:SourceRevisionId=$revision" -o (Join-Path $stage 'LegacyBatch') "-bl:$logs/publish-legacy-{}.binlog" *> (Join-Path $logs 'publish-legacy.log')
    if ($LASTEXITCODE -ne 0) { throw "Legacy publish failed. See $logs/publish-legacy.log" }
    Move-Item -LiteralPath (Join-Path $stage '3DS.Progressive.exe') -Destination (Join-Path $stage 'DefinitiveRandomizer.exe')
    foreach ($destination in @('custom_balance_templates','LegacyBatch/custom_balance_templates','Templates','LegacyBatch/Templates')) {
        New-Item -ItemType Directory -Path (Join-Path $stage $destination) -Force | Out-Null
    }
    # Package only repository-owned defaults, never private recipes or local _state.
    $defaults = @(& git ls-files custom_balance_templates)
    foreach ($file in $defaults) {
        Copy-Item -LiteralPath (Join-Path $repo $file) -Destination (Join-Path $stage 'custom_balance_templates') -Force
        Copy-Item -LiteralPath (Join-Path $repo $file) -Destination (Join-Path $stage 'LegacyBatch/custom_balance_templates') -Force
    }
    foreach ($file in @(& git ls-files pk3DS.WinForms/Templates)) {
        Copy-Item -LiteralPath (Join-Path $repo $file) -Destination (Join-Path $stage 'Templates') -Force
        Copy-Item -LiteralPath (Join-Path $repo $file) -Destination (Join-Path $stage 'LegacyBatch/Templates') -Force
    }
    Copy-Item -LiteralPath (Join-Path $repo 'pk3DS.WinForms/Templates/field_items.txt') -Destination (Join-Path $stage 'custom_balance_templates/field_items.txt') -Force
    Copy-Item -LiteralPath (Join-Path $repo 'pk3DS.WinForms/Templates/field_items.txt') -Destination (Join-Path $stage 'LegacyBatch/custom_balance_templates/field_items.txt') -Force
    Copy-Item -LiteralPath (Join-Path $repo 'LICENSE.md') -Destination $stage
    New-Item -ItemType Directory -Path (Join-Path $stage 'docs') -Force | Out-Null
    foreach ($document in @('PRIMEROS_PASOS.md','RESPALDO_Y_RECUPERACION.md','COMPATIBILIDAD_PUBLICA.md','LIMITACIONES_ESTABLE.md')) {
        Copy-Item -LiteralPath (Join-Path $repo "docs/3ds-progressive/$document") -Destination (Join-Path $stage 'docs')
    }
    # Ship the third-party licenses in docs/third-party as plain files, not only as embedded resources.
    New-Item -ItemType Directory -Path (Join-Path $stage 'third-party') -Force | Out-Null
    foreach ($file in @(& git ls-files docs/third-party)) {
        Copy-Item -LiteralPath (Join-Path $repo $file) -Destination (Join-Path $stage 'third-party') -Force
    }
    $packageNotes = $distribution.notes
    foreach ($guide in @('PRIMEROS_PASOS.md','RESPALDO_Y_RECUPERACION.md','COMPATIBILIDAD_PUBLICA.md','LIMITACIONES_ESTABLE.md')) {
        $packageNotes = $packageNotes.Replace("]($guide)", "](docs/$guide)")
    }
    $packageNotes | Set-Content -LiteralPath (Join-Path $stage 'LEEME.md') -Encoding utf8
    $packageNotes | Set-Content -LiteralPath (Join-Path $stage 'RELEASE_NOTES.md') -Encoding utf8
    [ordered]@{
        version = $Version; commit = $revision; sourceTree = (& git rev-parse 'HEAD^{tree}').Trim()
        sourceClean = $true; configuration = 'Release'; runtimeIdentifier = 'win-x64'; selfContained = $true
        sdk = (& dotnet --version).Trim(); publicRelease = $distribution.publicRelease
        distributionMode = $distribution.mode; publicReleaseCommit = $distribution.publicReleaseCommit
        legacyProductVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $stage 'LegacyBatch/pk3DS.WinForms.exe')).ProductVersion
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $stage 'BUILD_PROVENANCE.json') -Encoding utf8
    "# Validation: $Version`n`nSource commit: $revision`n`nWPF/Core/LegacyBatch self-contained publish succeeded. Required dependencies, templates and package exclusions are checked by Publish-Preview.ps1 before compression. SHA256SUMS.txt covers every payload file except itself. Installation and UI validation must be recorded separately against the final ZIP; no game validation is claimed by this packaging step." | Set-Content -LiteralPath (Join-Path $stage 'VALIDATION_REPORT.md') -Encoding utf8
    "Version: $Version`nCommit: $revision`nSource: https://github.com/joanjuz/Definitive-Randomizer/tree/$revision" | Set-Content -LiteralPath (Join-Path $stage 'VERSION.txt') -Encoding utf8
    # Only remove development metadata from this newly generated package.
    Get-ChildItem -LiteralPath $stage -File -Recurse -Force | Where-Object { $_.Extension -in @('.pdb','.binlog','.log') -or $_.Name -in @('.gitignore','Preparar-Mobipeg.ps1') } | ForEach-Object {
        if (-not $_.FullName.StartsWith($stage+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw 'Unexpected package path.' }
        Remove-Item -LiteralPath $_.FullName -Force
    }
    # The optional Eris-Ultranova balance ships unchanged in its own folder; it is never a default.
    foreach ($file in @(& git ls-files plantillas-opcionales/eris-ultranova)) {
        $packaged = Join-Path $stage $file
        if (-not (Test-Path -LiteralPath $packaged) -or (Get-FileHash -LiteralPath $packaged -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath (Join-Path $repo $file) -Algorithm SHA256).Hash) { throw "Optional template missing or changed while packaging: $file" }
    }
    foreach ($required in @('DefinitiveRandomizer.exe','LegacyBatch/pk3DS.WinForms.exe','custom_balance_templates/field_items.txt','plantillas-opcionales/eris-ultranova/LEEME.md','Templates/trainer_better_movesets.txt','Tools/Mobipeg/ffmpeg.exe','Tools/Mobipeg/ffprobe.exe','Tools/Mobipeg/mobipeg-v2.3-source.tar.gz','LICENSE.md','LEEME.md','third-party/PokeFeur-LICENSE.txt','third-party/pkNX-LICENSE.txt')) {
        if (-not (Test-Path -LiteralPath (Join-Path $stage $required))) { throw "Missing packaged dependency: $required" }
    }
    # Neutral .NET resources suffice; app labels and ROM language banks are unaffected.
    $satellites = @(Get-ChildItem -LiteralPath $stage -Recurse -File -Filter '*.resources.dll')
    if ($satellites.Count) { throw 'Unexpected localized runtime assemblies in the compact package.' }
    foreach ($file in $defaults) {
        $sourceHash = (Get-FileHash -LiteralPath (Join-Path $repo $file) -Algorithm SHA256).Hash
        foreach ($folder in @('custom_balance_templates','LegacyBatch/custom_balance_templates')) {
            $packaged = Join-Path (Join-Path $stage $folder) (Split-Path $file -Leaf)
            if ((Get-FileHash -LiteralPath $packaged -Algorithm SHA256).Hash -ne $sourceHash) { throw "Template changed while packaging: $file" }
        }
    }
    $forbidden = @(Get-ChildItem -LiteralPath $stage -Recurse -File -Force | Where-Object { $_.Extension -in @('.3ds','.cia','.cxi','.cci','.rom','.nds','.pdb','.binlog','.log','.bak') -or $_.FullName -match '[\\/](_state|ErisTemplate|sprites)[\\/]' })
    if ($forbidden.Count) { throw 'Package contains private or generated data.' }
    $hashes = Get-ChildItem -LiteralPath $stage -Recurse -File | Sort-Object FullName | ForEach-Object {
        '{0}  {1}' -f (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(),$_.FullName.Substring($stage.Length+1).Replace('\','/')
    }
    $hashes | Set-Content -LiteralPath (Join-Path $stage 'SHA256SUMS.txt') -Encoding utf8
    $tooLong = @(Get-ChildItem -LiteralPath $stage -Recurse -File | Where-Object { $_.FullName.Length -gt $maxPath })
    if ($tooLong.Count) { throw "Packaged path too long for Windows PowerShell: $($tooLong[0].FullName)" }
    Compress-Archive -LiteralPath $stage -DestinationPath $zip -CompressionLevel Optimal
    '{0}  {1}' -f (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant(),(Split-Path $zip -Leaf) | Set-Content -LiteralPath (Join-Path $output 'SHA256SUMS.txt') -Encoding utf8
    Write-Output "Package: $zip"
} finally { Pop-Location }
