param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [Parameter(Mandatory)][string]$NotesFile
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$repo = 'LemonPenis/FrameMark'
$tag = "v$Version"
$expected = [Version]"$Version.0"
if ($expected.ToString(3) -cne $Version) { throw 'Use a version such as 1.3.0.' }
$dist = Join-Path $root ('dist\' + $expected.ToString(3))
$notes = [IO.File]::ReadAllText((Get-Item -LiteralPath $NotesFile).FullName, [Text.UTF8Encoding]::new($false,$true))
if (!$notes.Trim()) { throw 'Release notes are empty.' }

function Invoke-FrameMarkGit([string[]]$GitArgs) {
    $result = git -C $root @GitArgs 2>$null
    if ($LASTEXITCODE) { throw 'Git validation failed.' }
    return $result
}
if (!(Test-Path -LiteralPath (Join-Path $root '.git')) -or
    (Invoke-FrameMarkGit @('rev-parse','--show-prefix')) -or
    (Invoke-FrameMarkGit @('remote','get-url','origin')) -cne "https://github.com/$repo.git") {
    throw 'Unexpected repository.'
}
if (Invoke-FrameMarkGit @('status','--porcelain','--untracked-files=all')) { throw 'Clean the working tree first.' }
$head = Invoke-FrameMarkGit @('rev-parse','HEAD')
if ($head -cnotmatch '^[a-f0-9]{40}$' -or $head -cne (Invoke-FrameMarkGit @('rev-parse','refs/remotes/origin/main'))) {
    throw 'HEAD must match origin/main.'
}

# Snapshot only these files in memory. Assets are never enumerated from a folder.
$assets = [ordered]@{}
foreach ($name in 'FrameMark.exe','FrameMark.exe.sig','FrameMark-Windows.zip') {
    $file = Get-Item -LiteralPath (Join-Path $dist $name)
    if ($file.Name -cne $name -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -or !$file.Length) {
        throw "Invalid release file $name."
    }
    if ($name -eq 'FrameMark.exe' -and $file.VersionInfo.FileVersion -cne $expected.ToString()) {
        throw 'The executable version does not match the release.'
    }
    $assets[$name] = [IO.File]::ReadAllBytes($file.FullName)
}
$keySource = [IO.File]::ReadAllText((Join-Path $root 'src\UpdateTrust.cs'))
$rsa = [Security.Cryptography.RSA]::Create()
try {
    $rsa.FromXmlString([regex]::Match($keySource,'PublicKeyXml\s*=\s*"([^"]+)"').Groups[1].Value)
    if (!$rsa.VerifyData($assets['FrameMark.exe'],$assets['FrameMark.exe.sig'],
        [Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)) {
        throw 'Invalid executable signature.'
    }
} finally { $rsa.Dispose() }

Add-Type -AssemblyName System.IO.Compression
$zip = [IO.Compression.ZipArchive]::new([IO.MemoryStream]::new($assets['FrameMark-Windows.zip']))
$sha = [Security.Cryptography.SHA256]::Create()
try {
    if ($zip.Entries.Count -ne 2) { throw 'Unexpected ZIP contents.' }
    foreach ($name in 'FrameMark.exe','README.md') {
        $entry = $zip.GetEntry($name)
        if (!$entry) { throw "Missing $name in ZIP." }
        $raw = $assets[$name]
        if ($name -eq 'README.md') { $raw = [IO.File]::ReadAllBytes((Join-Path $root $name)) }
        if ($entry.Length -ne $raw.Length) { throw "Wrong size for $name in ZIP." }
        $stream = $entry.Open()
        try {
            if ([Convert]::ToBase64String($sha.ComputeHash($stream)) -cne [Convert]::ToBase64String($sha.ComputeHash($raw))) {
                throw "Mismatched $name in ZIP."
            }
        } finally { $stream.Dispose() }
    }
} finally { $zip.Dispose(); $sha.Dispose() }

function Get-FrameMarkToken {
    $previousGcm = $env:GCM_INTERACTIVE
    $previousPrompt = $env:GIT_TERMINAL_PROMPT
    try {
        $env:GCM_INTERACTIVE = 'Never'
        $env:GIT_TERMINAL_PROMPT = '0'
        $lines = @('protocol=https','host=github.com','username=LemonPenis','') | git -C $root credential fill 2>$null
        if ($LASTEXITCODE -eq 0) {
            foreach ($line in $lines) { if ($line.StartsWith('password=')) { return $line.Substring(9) } }
        }
    } catch { }
    finally { $env:GCM_INTERACTIVE = $previousGcm; $env:GIT_TERMINAL_PROMPT = $previousPrompt }
    throw 'Sign into Git Credential Manager as LemonPenis first.'
}

function Invoke-FrameMarkApi([string]$Method,[string]$Endpoint,$Body=$null) {
    $server = 'https://api.github.com'
    if ($Body -is [byte[]]) { $server = 'https://uploads.github.com' }
    $request = [Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::new($Method),$server+$Endpoint)
    $response = $null
    $status = 'connection failure'
    try {
        if ($Body -is [byte[]]) {
            $request.Content = [Net.Http.ByteArrayContent]::new($Body)
            $request.Content.Headers.ContentType = [Net.Http.Headers.MediaTypeHeaderValue]::new('application/octet-stream')
        } elseif ($null -ne $Body) {
            $request.Content = [Net.Http.StringContent]::new(($Body | ConvertTo-Json -Compress),[Text.Encoding]::UTF8,'application/json')
        }
        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        $status = [int]$response.StatusCode
        if (!$response.IsSuccessStatusCode) { throw 'Request failed.' }
        $response.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json
    } catch { throw "GitHub $Method $Endpoint failed ($status)." }
    finally { if ($response) { $response.Dispose() }; $request.Dispose() }
}

Add-Type -AssemblyName System.Net.Http
$handler = [Net.Http.HttpClientHandler]::new()
$handler.AllowAutoRedirect = $false
$client = [Net.Http.HttpClient]::new($handler)
try {
    try {
        $client.DefaultRequestHeaders.UserAgent.ParseAdd('FrameMark-Release')
        $client.DefaultRequestHeaders.Authorization = [Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer',(Get-FrameMarkToken))
    } catch { throw 'GitHub authentication failed. Check Git Credential Manager.' }
    $base = "/repos/$repo"
    if ((Invoke-FrameMarkApi GET '/user').id -ne 35719185) { throw 'Wrong GitHub account.' }
    $remote = Invoke-FrameMarkApi GET $base
    if ($remote.visibility -cne 'public' -or $remote.id -ne 1510858171) { throw 'Check the destination repository and visibility.' }
    if ((Invoke-FrameMarkApi GET "$base/git/ref/heads/main").object.sha -cne $head) { throw 'Remote main differs from HEAD.' }
    if ((Invoke-FrameMarkApi GET "$base/git/matching-refs/tags/$tag") | Where-Object { $_.ref -ceq "refs/tags/$tag" }) {
        throw "Tag $tag exists. No changes made."
    }
    $page = 1
    do {
        $list = Invoke-FrameMarkApi GET "$base/releases?per_page=100&page=$page"
        if ($list.tag_name -contains $tag) { throw "Release or draft $tag already exists." }
        $page++
    } while ($list.Count -eq 100)

    $draft = Invoke-FrameMarkApi POST "$base/releases" @{
        tag_name=$tag; target_commitish=$head; name="FrameMark $Version"; body=$notes; draft=$true
    }
    $id = [long]$draft.id
    if (!$id -or !$draft.draft -or $draft.tag_name -cne $tag) { throw 'Unexpected release draft.' }
    Write-Output "Created draft $id. If interrupted, review this draft before retrying."
    $path = "$base/releases/$id"
    foreach ($name in $assets.Keys) {
        $item = Invoke-FrameMarkApi POST "$path/assets?name=$name" $assets[$name]
        if ($item.state -ne 'uploaded' -or $item.name -cne $name -or $item.size -ne $assets[$name].Length) {
            throw "Upload failed for $name. Draft retained."
        }
    }
    $check = Invoke-FrameMarkApi GET $path
    if (!$check.draft -or $check.target_commitish -cne $head -or $check.tag_name -cne $tag -or $check.assets.Count -ne $assets.Count) {
        throw 'Draft changed. Publication stopped.'
    }
    foreach ($name in $assets.Keys) {
        $match = @($check.assets | Where-Object { $_.name -ceq $name -and $_.state -eq 'uploaded' })
        if ($match.Count -ne 1 -or $match[0].size -ne $assets[$name].Length) { throw "Invalid draft asset $name." }
    }
    $published = Invoke-FrameMarkApi PATCH $path @{ draft=$false }
    if ($published.id -ne $id -or $published.draft -or $published.tag_name -cne $tag) { throw 'Check the release on GitHub.' }
    Write-Output "https://github.com/$repo/releases/tag/$tag"
} finally { $client.Dispose() }
