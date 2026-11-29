<#
.SYNOPSIS
    Updates Defender's definitions and scans the release with them.
.DESCRIPTION
    The cheapest gate there is. Defender is what most people who download this run,
    so what it says about a release is worth knowing before the release is
    published rather than from a user's report afterwards.

    A scan of the files on disk is not asked what a download is asked. When a
    browser saves a file, Defender checks it as a download, and Microsoft's cloud
    can answer with a detection that this scan never receives, for a release that
    passed every check here. After one such download this machine keeps the answer
    for a while, and the scan of the same file flags it too. The published check
    runs the download check itself: Edge downloads each published file into a
    temporary folder, and the verdict Defender gives that download is reported.

    Run without -Path or -Url, it asks what to check: the local release output,
    the published files, or both.

    Definitions are updated first because a scan is only as current as they are. A
    detection can appear when new definitions land, and one seen yesterday can be
    gone today: this release was flagged at 1.457.375 and clean at 1.457.382 a few
    hours later.

    A detection here is usually a false positive. A controller emulator presents a
    virtual device and reads real ones, which is what input-stealing software does,
    so behavioural and machine-learning families score it highly. Treat it as a
    reason to report the file, which App_3_ReportFalsePositive_Microsoft.ps1 does, rather than
    as evidence the build is unsafe.

    The files are never removed or quarantined: their scan runs with remediation
    off, so a detection cannot delete the release that has just been built. A
    flagged download is quarantined as any download is, which removes only the
    temporary copy.
.PARAMETER Path
    Files or folders to scan. The menu's local choice scans the release output
    folders named in App_1_Sign_and_Zip.json.
.PARAMETER Url
    Published download links to check the way a person gets them. Edge downloads
    each one headless, with a profile of its own, into a temporary folder that is
    deleted afterwards. Links and -Path can be given together. The menu's
    published choice checks every file of the newest release of each line in
    App_1_Sign_and_Zip.json.
.PARAMETER SkipUpdate
    Scans with the definitions already installed. Use it offline, or when you have
    just updated and want the same definitions twice.
.PARAMETER Quiet
    Says nothing unless something is flagged or could not be scanned, for a caller
    that has its own report to write.
.PARAMETER PassThru
    Writes one object per file so a caller can act on the result. Left out, the
    verdicts are printed and nothing is written to the pipeline, because a page of
    objects is not what a person running this wants to read.
.EXAMPLE
    PS> .\App_4_DefenderScan.ps1
    Asks whether to check the local release output, the published files or both,
    updates definitions, and lists the verdict for each file.
.EXAMPLE
    PS> .\App_4_DefenderScan.ps1 -Path Files.v4\x360ce.zip -SkipUpdate
    Scans one file with the definitions already installed.
.EXAMPLE
    PS> .\App_4_DefenderScan.ps1 -Url https://github.com/x360ce/x360ce/releases/latest/download/x360ce.zip
    Downloads the published zip with Edge and says whether Defender stops it.
.OUTPUTS
    With -PassThru, one object per file scanned or link downloaded, with Name, Path,
    Clean, Threats and ExitCode (empty for a link), so a caller can act on the
    result rather than read the text.
.NOTES
    Exits non-zero when anything is flagged, so it can gate a release step.

    The scanner does not resolve a relative path against the current folder. It
    answers 0x80508023 instead, which reads like a scanning failure and means it
    could not find the file, so every path given to it here is a full one.
#>
[CmdletBinding()]
param(
    [string[]]$Path,
    [string[]]$Url,
    [switch]$SkipUpdate,
    [switch]$Quiet,
    [switch]$PassThru
)

$ErrorActionPreference = "Stop"

#------------------------------------------------------------------------------
# The scanner.
#------------------------------------------------------------------------------

# Defender ships in two places: a stable path, and a versioned platform folder
# which is where updates actually live. The newest platform folder wins.
function Get-Scanner {
    $platform = Get-ChildItem "$env:ProgramData\Microsoft\Windows Defender\Platform" -Directory -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending | Select-Object -First 1
    if ($platform) {
        $inPlatform = Join-Path $platform.FullName "MpCmdRun.exe"
        if (Test-Path -LiteralPath $inPlatform) { return $inPlatform }
    }
    $inProgramFiles = Join-Path $env:ProgramFiles "Windows Defender\MpCmdRun.exe"
    if (Test-Path -LiteralPath $inProgramFiles) { return $inProgramFiles }
    return $null
}

function Get-DefinitionVersion {
    try { return (Get-MpComputerStatus).AntivirusSignatureVersion }
    catch { return "" }
}

#------------------------------------------------------------------------------
# What to scan.
#------------------------------------------------------------------------------

function Resolve-Path2 {
    param([string]$Path)
    return [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($PSScriptRoot, $Path))
}

# The applications the release publishes, read from the file the sign step is
# configured by, so there is no second list to keep in step.
function Get-ReleaseApp {
    $configPath = Join-Path $PSScriptRoot "App_1_Sign_and_Zip.json"
    if (-not (Test-Path -LiteralPath $configPath)) { return @() }
    $json = Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json
    $apps = @(if ($json.PSObject.Properties.Name -contains "Apps") { $json.Apps } else { $json })
    return @($apps | Where-Object { $_.FilesDir })
}

# The release output folders, which are what a user downloads.
function Get-DefaultTarget {
    return @((Get-ReleaseApp).FilesDir | Select-Object -Unique | ForEach-Object { Resolve-Path2 $_ })
}

$releasesApi = "https://api.github.com/repos/x360ce/x360ce/releases?per_page=30"

# The files people download now: every file of the newest published release of
# each line, from the same release list the updater reads. A release is titled
# "X360CE {version}", so its line is the first number of the version.
function Get-PublishedLink {
    $releases = @(Invoke-RestMethod -Uri $releasesApi `
            -Headers @{ "User-Agent" = "x360ce-release"; "Accept" = "application/vnd.github+json" } |
        ForEach-Object { $_ } |
        Where-Object { -not $_.draft -and -not $_.prerelease } |
        Sort-Object { [datetime]$_.published_at } -Descending)
    $majors = @((Get-ReleaseApp).Line | Where-Object { $_ } | Select-Object -Unique | ForEach-Object { $_.TrimStart("v") })
    foreach ($major in $majors) {
        $release = $releases | Where-Object { $_.name -like "X360CE $major.*" } | Select-Object -First 1
        if (-not $release) {
            Write-Host "  No published x360ce $major release was found." -ForegroundColor Yellow
            continue
        }
        if (-not $Quiet) { Write-Host "  $($release.name): $(@($release.assets.name) -join ', ')" }
        $release.assets | ForEach-Object { $_.browser_download_url }
    }
}

# Asked only when neither -Path nor -Url says what to check.
function Read-ScanChoice {
    $folders = @(Get-DefaultTarget | ForEach-Object { Split-Path -Leaf $_ }) -join ", "
    Write-Host "What should Defender check?"
    Write-Host "  1  Local: the release output in $folders"
    Write-Host "  2  Published: the newest release of each line, downloaded with Edge"
    Write-Host "  3  Both"
    while ($true) {
        $answer = "$(Read-Host "Choice [3]")".Trim()
        if (-not $answer) { return "3" }
        if ($answer -in "1", "2", "3") { return $answer }
    }
}

# Every file behind whatever was asked for, whether that was a file or a folder.
function Get-FileToScan {
    param([string[]]$Targets)
    $scannable = @(".exe", ".dll", ".zip", ".cab", ".msi", ".sys")
    $found = New-Object System.Collections.Generic.List[object]
    $seen = @{}
    foreach ($target in $Targets) {
        $full = if ([System.IO.Path]::IsPathRooted($target)) { $target } else { Resolve-Path2 $target }
        if (-not (Test-Path -LiteralPath $full)) {
            Write-Host "  Not there: $full" -ForegroundColor Yellow
            continue
        }
        $items = if (Test-Path -LiteralPath $full -PathType Container) {
            Get-ChildItem -LiteralPath $full -File
        }
        else {
            Get-Item -LiteralPath $full
        }
        foreach ($item in $items) {
            if ($item.Extension -notin $scannable) { continue }
            if ($seen.ContainsKey($item.FullName)) { continue }
            $seen[$item.FullName] = $true
            $found.Add($item)
        }
    }
    return $found
}

#------------------------------------------------------------------------------
# Scan.
#------------------------------------------------------------------------------

# One file, one answer. The exit code alone cannot be trusted: 2 means both "found
# something" and "could not scan", and the two need different responses, so what
# the scanner printed decides which it was.
function Invoke-Scan {
    param([string]$Scanner, $Item)
    $output = & $Scanner -Scan -ScanType 3 -File $Item.FullName -DisableRemediation 2>&1 | Out-String
    $code = $LASTEXITCODE
    $threats = @($output -split "`r?`n" |
        Where-Object { $_ -match "^Threat\s+:" } |
        ForEach-Object { ($_ -split ":", 2)[1].Trim() })
    $finished = $output -match "Scan finished"
    return [PSCustomObject]@{
        Name     = "$($Item.Directory.Name)\$($Item.Name)"
        Path     = $Item.FullName
        Clean    = ($code -eq 0)
        Scanned  = ($code -eq 0 -or $finished)
        Threats  = $threats
        ExitCode = $code
        Output   = $output.Trim()
    }
}

#------------------------------------------------------------------------------
# Download.
#------------------------------------------------------------------------------

# Long enough for the largest release asset on a slow connection. A link that
# starts no download, such as a mistyped one, is given up much sooner.
$downloadTimeoutSeconds = 300
$downloadStartSeconds = 30

function Get-Edge {
    $key = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe"
    $edge = (Get-ItemProperty -LiteralPath $key -ErrorAction SilentlyContinue).'(default)'
    if ($edge -and (Test-Path -LiteralPath $edge)) { return $edge }
    return $null
}

# What Defender stopped in one download folder. Its records name the folder in
# their resources and the threat only by number, which the threat list names.
# The folder is matched by its name, which is unique, because the temporary
# folder's path can be written in short 8.3 form here and long form there.
function Get-DownloadThreat {
    param([string]$FolderName, [datetime]$Since)
    $ids = @(Get-MpThreatDetection -ErrorAction SilentlyContinue |
        Where-Object {
            $_.InitialDetectionTime -ge $Since -and
            ($_.Resources -join ";").IndexOf($FolderName, [StringComparison]::OrdinalIgnoreCase) -ge 0
        } |
        ForEach-Object { $_.ThreatID } | Select-Object -Unique)
    if ($ids.Count -eq 0) { return @() }
    $names = @(Get-MpThreat -ErrorAction SilentlyContinue |
        Where-Object { $_.ThreatID -in $ids } | ForEach-Object { $_.ThreatName })
    if ($names.Count -gt 0) { return $names }
    return @($ids | ForEach-Object { "threat $_" })
}

# One link, downloaded the way a person downloads it, because that is the only way
# to get the verdict a person gets. Edge runs headless with a profile of its own,
# so no window opens and the browser in everyday use is untouched. A download is
# flagged when Defender records a detection in its folder, and finished when Edge
# has renamed its partial file. Defender can still remove a file just after Edge
# names it, so a finished download counts as clean only once it has stayed a few
# seconds without a detection.
function Invoke-DownloadScan {
    param([string]$Edge, [string]$Link)
    $folderName = "x360ce-download-" + [guid]::NewGuid().ToString("N")
    $work = Join-Path ([System.IO.Path]::GetTempPath()) $folderName
    $profileDir = Join-Path $work "profile"
    $downloads = Join-Path $work "downloads"
    New-Item -ItemType Directory -Force -Path (Join-Path $profileDir "Default"), $downloads | Out-Null
    $preferences = @{ download = @{ default_directory = $downloads; prompt_for_download = $false } } | ConvertTo-Json
    [System.IO.File]::WriteAllText((Join-Path $profileDir "Default\Preferences"), $preferences)
    $since = (Get-Date).AddSeconds(-1)
    $arguments = @("--headless=new", "--user-data-dir=`"$profileDir`"", "--no-first-run",
        "--no-default-browser-check", "`"$Link`"")
    Start-Process -FilePath $Edge -ArgumentList $arguments | Out-Null
    $threats = @()
    $saved = $null
    $begun = $false
    $startBy = (Get-Date).AddSeconds($downloadStartSeconds)
    $deadline = (Get-Date).AddSeconds($downloadTimeoutSeconds)
    try {
        while ((Get-Date) -lt $deadline) {
            Start-Sleep -Seconds 2
            $threats = @(Get-DownloadThreat -FolderName $folderName -Since $since)
            if ($threats.Count -gt 0) { break }
            $files = @(Get-ChildItem -LiteralPath $downloads -File -ErrorAction SilentlyContinue)
            if ($files.Count -eq 0) {
                if ((Get-Date) -gt $startBy) { break }
                continue
            }
            $begun = $true
            if (@($files | Where-Object { $_.Extension -eq ".crdownload" }).Count -gt 0) { continue }
            Start-Sleep -Seconds 5
            $threats = @(Get-DownloadThreat -FolderName $folderName -Since $since)
            $saved = Get-ChildItem -LiteralPath $downloads -File -ErrorAction SilentlyContinue | Select-Object -First 1
            break
        }
    }
    finally {
        # Only the Edge processes started with this download's profile.
        $processes = @(Get-CimInstance Win32_Process -Filter "Name = 'msedge.exe'" |
            Where-Object { $_.CommandLine -and $_.CommandLine.Contains($profileDir) })
        foreach ($process in $processes) { Stop-Process -Id $process.ProcessId -ErrorAction SilentlyContinue }
        if ($processes.Count -gt 0) { Wait-Process -Id $processes.ProcessId -Timeout 10 -ErrorAction SilentlyContinue }
        Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    }
    $output = ""
    if ($threats.Count -eq 0 -and -not $saved) {
        $output = if ($begun) { "Edge did not finish the download within $downloadTimeoutSeconds seconds." }
        else { "Edge started no download within $downloadStartSeconds seconds. Is the link right?" }
    }
    return [PSCustomObject]@{
        Name     = [System.IO.Path]::GetFileName(([Uri]$Link).AbsolutePath)
        Path     = $Link
        Clean    = ($threats.Count -eq 0 -and $null -ne $saved)
        Scanned  = ($threats.Count -gt 0 -or $null -ne $saved)
        Threats  = $threats
        ExitCode = $null
        Output   = $output
    }
}

#------------------------------------------------------------------------------
# Report.
#------------------------------------------------------------------------------

function Write-Verdict {
    param($Result)
    if ($Result.Clean) {
        if (-not $Quiet) { Write-Host ("  {0,-10}  {1}" -f "clean", $Result.Name) }
        return
    }
    if (-not $Result.Scanned) {
        $exit = if ($null -ne $Result.ExitCode) { "  (exit $($Result.ExitCode))" } else { "" }
        Write-Host ("  {0,-10}  {1}{2}" -f "NOT SCANNED", $Result.Name, $exit) -ForegroundColor Yellow
        $Result.Output -split "`r?`n" | ForEach-Object { Write-Host "              $_" }
        return
    }
    Write-Host ("  {0,-10}  {1}  {2}" -f "FLAGGED", $Result.Name, ($Result.Threats -join ", ")) -ForegroundColor Red
}

#------------------------------------------------------------------------------
# Run.
#------------------------------------------------------------------------------

$scanner = Get-Scanner
if (-not $scanner) {
    Write-Host "Defender is not installed on this machine, so nothing was scanned." -ForegroundColor Yellow
    exit 1
}

# The menu fills in the same two lists the parameters do, so everything after it
# runs one way however it was asked.
if (-not $Path -and -not $Url) {
    $choice = Read-ScanChoice
    if ($choice -in "1", "3") { $Path = Get-DefaultTarget }
    if ($choice -in "2", "3") { $Url = @(Get-PublishedLink) }
}

if (-not $SkipUpdate) {
    $before = Get-DefinitionVersion
    if (-not $Quiet) { Write-Host "Updating definitions..." }
    & $scanner -SignatureUpdate | Out-Null
    $after = Get-DefinitionVersion
    if (-not $Quiet) {
        if ($after -and $after -ne $before) {
            Write-Host "  Definitions: $before -> $after"
        }
        else {
            Write-Host "  Definitions: $after, already current"
        }
    }
}
elseif (-not $Quiet) {
    Write-Host "  Definitions: $(Get-DefinitionVersion), not updated"
}

$files = @(if ($Path) { Get-FileToScan $Path })
if ($files.Count -eq 0 -and -not $Url) {
    Write-Host "Nothing to scan. Build the release first, or name a file with -Path." -ForegroundColor Yellow
    exit 1
}
$edge = $null
if ($Url) {
    $edge = Get-Edge
    if (-not $edge) {
        Write-Host "Edge is not installed on this machine, so no link was downloaded." -ForegroundColor Yellow
        exit 1
    }
}

$results = New-Object System.Collections.Generic.List[object]
if ($files.Count -gt 0) {
    if (-not $Quiet) { Write-Host "Scanning $($files.Count) file(s)." }
    foreach ($item in $files) {
        $result = Invoke-Scan -Scanner $scanner -Item $item
        $results.Add($result)
        Write-Verdict $result
    }
}
if ($Url) {
    if (-not $Quiet) { Write-Host "Downloading $($Url.Count) link(s) with Edge." }
    foreach ($link in $Url) {
        $result = Invoke-DownloadScan -Edge $edge -Link $link
        $results.Add($result)
        Write-Verdict $result
    }
}

$flagged = @($results | Where-Object { -not $_.Clean -and $_.Scanned })
$unscanned = @($results | Where-Object { -not $_.Scanned })

if (-not $Quiet) { Write-Host "" }
if ($flagged.Count -gt 0) {
    Write-Host "$($flagged.Count) file(s) flagged. On this software that is usually a false" -ForegroundColor Yellow
    Write-Host "positive: check the same file on VirusTotal with App_2_VirusTotal.ps1, and if" -ForegroundColor Yellow
    Write-Host "other engines disagree, report it with App_3_ReportFalsePositive_Microsoft.ps1." -ForegroundColor Yellow
}
elseif ($unscanned.Count -eq 0 -and -not $Quiet) {
    Write-Host "Defender finds nothing in this release." -ForegroundColor Green
    if (-not $Url) {
        Write-Host "A browser download can still be stopped: once published, choose Published or pass -Url."
    }
}

# Only when asked for. A person gets the lines above; a script gets the objects.
if ($PassThru) { $results }

if ($flagged.Count -gt 0 -or $unscanned.Count -gt 0) { exit 1 }
