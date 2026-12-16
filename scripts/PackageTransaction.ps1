# Package publication helpers. Every recursive move/delete stays inside the workspace.
function Assert-PackagePath([string]$Path, [string]$Workspace) {
    $absolute = [IO.Path]::GetFullPath($Path)
    $base = [IO.Path]::GetFullPath($Workspace).TrimEnd('\') + '\'
    if (-not $absolute.StartsWith($base, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Package target escapes workspace: $absolute"
    }
    return $absolute
}

function Move-PackageItem([string]$Source, [string]$Destination) {
    # Windows 上刚生成的 zip / setup.exe 可能被实时防病毒或索引器短暂打开；目录重命名会因此报 Access denied。
    $attempt = 0
    while ($true) {
        try {
            Move-Item -LiteralPath $Source -Destination $Destination -ErrorAction Stop
            return
        }
        catch {
            $attempt++
            if ($attempt -ge 10) { throw }
            Start-Sleep -Milliseconds (150 * $attempt)
        }
    }
}

function Publish-PackageSet([string]$Workspace, [string]$Stage, [string]$Dist) {
    $backup = Assert-PackagePath (Join-Path $Stage 'previous') $Workspace
    New-Item -ItemType Directory -Path $backup -Force | Out-Null
    $saved = @()
    $promoted = @()
    try {
        foreach ($name in @('dev', 'release')) {
            $source = Assert-PackagePath (Join-Path $Stage $name) $Workspace
            $target = Assert-PackagePath (Join-Path $Dist $name) $Workspace
            $old = Assert-PackagePath (Join-Path $backup $name) $Workspace
            if (Test-Path -LiteralPath $target) {
                Move-PackageItem $target $old
                $saved += $name
            }
            Move-PackageItem $source $target
            $promoted += $name
        }
    }
    catch {
        $failure = $_
        $rollback = @()
        foreach ($name in @('release', 'dev')) {
            $source = Assert-PackagePath (Join-Path $Stage $name) $Workspace
            $target = Assert-PackagePath (Join-Path $Dist $name) $Workspace
            $old = Assert-PackagePath (Join-Path $backup $name) $Workspace
            try {
                if ($promoted -contains $name) { Move-PackageItem $target $source }
                if ($saved -contains $name) { Move-PackageItem $old $target }
            }
            catch { $rollback += $_.Exception.Message }
        }
        if ($rollback.Count -gt 0) {
            throw "Publish failed: $failure; rollback incomplete, retained at $Stage : $($rollback -join '; ')"
        }
        throw $failure
    }
}

function Test-PackageZip([string]$Source, [string]$ZipPath, [string]$Prefix) {
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($ZipPath)
    try {
        $base = [IO.Path]::GetFullPath($Source).TrimEnd('\') + '\'
        $files = @(Get-ChildItem -LiteralPath $Source -Recurse -File)
        if ($zip.Entries.Count -ne $files.Count) {
            throw "Zip entry count mismatch: $ZipPath"
        }
        foreach ($file in $files) {
            $relative = $file.FullName.Substring($base.Length).Replace('\', '/')
            $name = if ([string]::IsNullOrEmpty($Prefix)) { $relative } else { "$Prefix/$relative" }
            $entry = $zip.GetEntry($name)
            if ($null -eq $entry -or $entry.Length -ne $file.Length) {
                throw "Zip entry missing/invalid: $name"
            }
            $input = $entry.Open()
            $disk = [IO.File]::OpenRead($file.FullName)
            $sha = [Security.Cryptography.SHA256]::Create()
            try {
                $actual = [Convert]::ToBase64String($sha.ComputeHash($input))
                $expected = [Convert]::ToBase64String($sha.ComputeHash($disk))
                if ($actual -ne $expected) { throw "Zip content mismatch: $name" }
            }
            finally {
                $sha.Dispose()
                $input.Dispose()
                $disk.Dispose()
            }
        }
    }
    finally {
        $zip.Dispose()
    }
}
