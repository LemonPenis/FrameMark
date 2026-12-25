param([string]$Path, [switch]$Initialize)
# The Windows key container is scoped to this publisher's current Windows account.
# The project and the distribution only contain the public verification key.
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot '..\src\UpdateTrust.cs'
if ($Initialize -and (Test-Path -LiteralPath $source)) { throw 'UpdateTrust.cs already exists.' }
$params = New-Object System.Security.Cryptography.CspParameters(24)
$params.KeyContainerName = 'FrameMark.LemonPenis.Release.1'
if ($Initialize) { $params.Flags = [System.Security.Cryptography.CspProviderFlags]::UseNonExportableKey }
else { $params.Flags = [System.Security.Cryptography.CspProviderFlags]::UseExistingKey }
$rsa = New-Object System.Security.Cryptography.RSACryptoServiceProvider(3072, $params)
try {
    $rsa.PersistKeyInCsp = $true
    $publicXml = $rsa.ToXmlString($false)
    if ($Initialize) {
        $code = @"
namespace FrameMark
{
    internal static class UpdateTrust
    {
        public const string PublicKeyXml = "$publicXml";
    }
}
"@
        [IO.File]::WriteAllText($source,$code,[Text.Encoding]::ASCII)
        Write-Output "Verification key generated ($($rsa.KeySize) bits)."
        return
    }
    if (!(Get-Content -Raw -LiteralPath $source).Contains($publicXml)) { throw 'The signing key does not match UpdateTrust.cs.' }
    if (!$Path) { throw 'Supply the local release executable via -Path.' }
    $exe = Get-Item -LiteralPath $Path
    if ($exe.Name -cne 'FrameMark.exe') { throw 'Expected FrameMark.exe.' }
    $bytes = [IO.File]::ReadAllBytes($exe.FullName)
    $signature = $rsa.SignData($bytes,'SHA256')
    if (!$rsa.VerifyData($bytes,'SHA256',$signature)) { throw 'Signature verification failed.' }
    [IO.File]::WriteAllBytes(($exe.FullName+'.sig'),$signature)
    Write-Output 'FrameMark.exe.sig verified.'
}
finally { $rsa.Dispose() }
