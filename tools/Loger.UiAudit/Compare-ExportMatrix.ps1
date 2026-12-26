# Compare two independent --export-matrix outputs without extracting the workbooks.
param(
    [Parameter(Mandatory = $true)][string]$Baseline,
    [Parameter(Mandatory = $true)][string]$Candidate
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Get-LogerExportHashes([string]$Directory) {
    $cases = Get-Content -LiteralPath (Join-Path $Directory 'matrix.json') -Raw | ConvertFrom-Json
    if ($cases.Count -ne 9 -or ($cases.status -ne 'PASS')) {
        throw "Expected nine successful batch cases in $Directory"
    }
    $files = Get-ChildItem -LiteralPath $Directory -Directory -Filter 'batch-*' |
        ForEach-Object { Get-ChildItem -LiteralPath $_.FullName -File }
    if ($files.Count -ne 16) { throw "Unexpected number of exports in $Directory" }
    foreach ($file in $files) {
        $key = "$($file.Directory.Name)/$($file.Name)"
        if ($file.Extension -eq '.csv') {
            "$key $((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash)"
            continue
        }
        if ($file.Extension -ne '.xlsx') { throw "Unexpected export $key" }
        $zip = [IO.Compression.ZipFile]::OpenRead($file.FullName)
        try {
            $entries = $zip.Entries | Where-Object { $_.FullName -like 'xl/*' }
            if (-not $entries) { throw "Missing workbook content in $key" }
            foreach ($entry in $entries) {
                $stream = $entry.Open()
                try {
                    "$key/$($entry.FullName) $((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash)"
                } finally { $stream.Dispose() }
            }
        } finally { $zip.Dispose() }
    }
}

$previous = Get-LogerExportHashes $Baseline
$current = Get-LogerExportHashes $Candidate
$diff = Compare-Object $previous $current -CaseSensitive
if ($diff) {
    $diff
    throw 'Export files or workbook content differ'
}
"Matched 16 exports across 9 cases ($($current.Count) file and workbook entries)."
