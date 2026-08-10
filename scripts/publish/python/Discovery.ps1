function Get-PortablePythonArchitecture([string]$runtime) {
    switch ($runtime) {
        'win-x86' { return 'win32' }
        'win-x64' { return 'amd64' }
        'win-arm64' { return 'arm64' }
        default { throw "Portable Python supports win-x86, win-x64 and win-arm64; received '$runtime'." }
    }
}

function Get-PortablePythonZipUrl([string]$version, [string]$runtime) {
    if ($version -notmatch '^3\.(?:1[2-9]|[2-9]\d)\.\d+$') {
        throw "PortablePythonVersion must be a supported Python 3 version (3.12 or newer). Received '$version'."
    }

    $architecture = Get-PortablePythonArchitecture $runtime
    return "https://www.python.org/ftp/python/$version/python-$version-embed-$architecture.zip"
}

function Test-PortablePythonArchive([string]$archivePath) {
    try {
        Add-Type -AssemblyName System.IO.Compression.FileSystem -ErrorAction SilentlyContinue
        $zip = [IO.Compression.ZipFile]::OpenRead($archivePath)
        try {
            $hasPython = $null -ne ($zip.Entries | Where-Object { $_.FullName -ieq 'python.exe' } | Select-Object -First 1)
            $hasPth = $null -ne ($zip.Entries | Where-Object { $_.FullName -match '\._pth$' } | Select-Object -First 1)
            return $hasPython -and $hasPth
        }
        finally {
            $zip.Dispose()
        }
    }
    catch {
        return $false
    }
}

function Resolve-PortablePythonSource(
    [string]$manualZipPath,
    [string]$version,
    [string]$runtime
) {
    $cacheDir = Join-Path $projectRoot '.tmp_build\python-cache'
    New-Item -ItemType Directory -Path $cacheDir -Force | Out-Null

    $archivePath = $manualZipPath
    if ([string]::IsNullOrWhiteSpace($archivePath)) {
        $url = Get-PortablePythonZipUrl $version $runtime
        $archivePath = Join-Path $cacheDir (Split-Path $url -Leaf)
        if (-not (Test-Path $archivePath -PathType Leaf)) {
            Write-Info "Downloading dedicated Python runtime: $url"
            try {
                Invoke-WebRequest -Uri $url -OutFile $archivePath
            }
            catch {
                throw "Failed to download the Python embeddable runtime from $url. Download it manually and pass -PortablePythonZipPath. $($_.Exception.Message)"
            }
        }
    }
    else {
        $archivePath = (Resolve-Path $archivePath -ErrorAction Stop).Path
    }

    if (-not (Test-Path $archivePath -PathType Leaf) -or
        [IO.Path]::GetExtension($archivePath) -ne '.zip' -or
        -not (Test-PortablePythonArchive $archivePath)) {
        throw "Portable Python source must be an official-style embeddable ZIP containing python.exe and *._pth: $archivePath"
    }

    return [PSCustomObject]@{
        ArchivePath = $archivePath
        Version = $version
        Architecture = Get-PortablePythonArchitecture $runtime
        SourceType = 'python.org-embeddable'
    }
}
