# Writes repo.json, the file Dalamud reads to offer installs and updates, from a finished release build.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$manifest = Get-Content "$root/Pathflow/bin/Release/Pathflow/Pathflow.json" -Raw | ConvertFrom-Json
$download = "$($manifest.RepoUrl)/releases/download/v$(([version]$manifest.AssemblyVersion).ToString(3))/latest.zip"

$entry = [ordered]@{
    Author              = $manifest.Author
    Name                = $manifest.Name
    InternalName        = $manifest.InternalName
    AssemblyVersion     = $manifest.AssemblyVersion
    Punchline           = $manifest.Punchline
    Description         = $manifest.Description
    ApplicableVersion   = $manifest.ApplicableVersion
    DalamudApiLevel     = $manifest.DalamudApiLevel
    RepoUrl             = $manifest.RepoUrl
    IconUrl             = $manifest.IconUrl
    Tags                = $manifest.Tags
    LastUpdate          = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    IsHide              = $false
    IsTestingExclusive  = $false
    DownloadLinkInstall = $download
    DownloadLinkUpdate  = $download
    DownloadLinkTesting = $download
}
ConvertTo-Json @($entry) -Depth 5 | Set-Content "$root/repo.json"
