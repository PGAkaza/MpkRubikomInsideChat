# Run with PowerShell 7 on the release workstation.
param([string]$Destination = "$PSScriptRoot\..\bin\Updates", [switch]$InitializeKey)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
$container = [Security.Cryptography.CspParameters]::new(24)
$container.KeyContainerName = 'MpkRubikomInsideChat.Release.v1'
$public = Join-Path $PSScriptRoot 'PublicKey.xml'
if (!$InitializeKey -or (Test-Path -LiteralPath $public)) {
    $container.Flags = [Security.Cryptography.CspProviderFlags]::UseExistingKey
}
$rsa = [Security.Cryptography.RSACryptoServiceProvider]::new(3072, $container)
try {
    if ($InitializeKey -and !(Test-Path -LiteralPath $public)) {
        [IO.File]::WriteAllText($public, $rsa.ToXmlString($false))
        return
    }
    if ($rsa.ToXmlString($false) -ne [IO.File]::ReadAllText($public).Trim()) { throw 'Wrong release signing key' }
    if ($InitializeKey) { return }

    $build = (Resolve-Path "$PSScriptRoot\..\bin\Release").Path
    $version = ([version][Diagnostics.FileVersionInfo]::GetVersionInfo("$build\CorpChatApp.exe").FileVersion).ToString(3)
    $dest = [IO.Directory]::CreateDirectory($Destination).FullName
    $stream = [IO.MemoryStream]::new()
    $zip = [IO.Compression.ZipArchive]::new($stream, 'Create', $true)
    try {
        foreach ($name in Get-Content "$PSScriptRoot\Files.txt") {
            $inputFile = [IO.File]::OpenRead((Join-Path $build $name))
            try {
                $entry = $zip.CreateEntry($name).Open()
                try { $inputFile.CopyTo($entry) } finally { $entry.Dispose() }
            } finally { $inputFile.Dispose() }
        }
    } finally { $zip.Dispose() }
    $bytes = $stream.ToArray()
    $stream.Dispose()
    $sha = [Security.Cryptography.SHA256]::Create()
    $hash = [Convert]::ToBase64String($sha.ComputeHash($bytes))
    $payload = [Text.Encoding]::UTF8.GetBytes("CorpChatApp|$version|$hash")
    $signature = [Convert]::ToBase64String($rsa.SignData($payload, $sha))
    $sha.Dispose()
    $manifest = @{ version=$version; sha256=$hash; signature=$signature } | ConvertTo-Json
    $name = "CorpChatApp-$version.zip"
    [IO.File]::WriteAllBytes("$dest\$name", $bytes)
    $temp = Join-Path $dest ([IO.Path]::GetRandomFileName())
    [IO.File]::WriteAllText($temp, $manifest)
    $target = Join-Path $dest 'latest.json'
    if ([IO.File]::Exists($target)) { [IO.File]::Replace($temp, $target, "$temp.bak"); [IO.File]::Delete("$temp.bak") }
    else { [IO.File]::Move($temp, $target) }
    Write-Output "Published $name to $dest"
} finally { $rsa.Dispose() }
