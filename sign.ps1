<#
  sign.ps1 - Authenticode signing helper for QuickSnap.exe

  Why: an unsigned, freshly built EXE has no reputation, so Windows SmartScreen
  ("Windows protected your PC") and some antivirus products block it. A valid
  Authenticode signature, ideally from a certificate trusted by the target
  machine, removes most of these warnings.

  Usage:
    1) Existing PFX certificate (password from -Password or QS_PFX_PASSWORD):
         .\sign.ps1 -Pfx QuickSnap.pfx -Password 123456
    2) Certificate already imported in the current user store:
         .\sign.ps1 -Thumbprint 0A1B2C3D...
    3) Self-signed code-signing certificate (internal/corporate deployment;
       the certificate must be trusted on the target machines):
         .\sign.ps1 -NewSelfSigned

  build.cmd calls this script automatically when QuickSnap.pfx exists or the
  QS_CERT_THUMBPRINT environment variable is set.
#>
param(
    [string]$ExePath = "QuickSnap.exe",
    [string]$Pfx,
    [string]$Password,
    [string]$Thumbprint,
    [switch]$NewSelfSigned,
    [string]$TimestampUrl = "http://timestamp.digicert.com",
    [string]$PfxOut = "QuickSnap.pfx"
)

$ErrorActionPreference = "Stop"

# Resolve generated files next to this script, not next to the caller's CWD.
if (-not [System.IO.Path]::IsPathRooted($PfxOut)) { $PfxOut = Join-Path $PSScriptRoot $PfxOut }


function New-SelfSignedCodeSigningCert {
    $cert = New-SelfSignedCertificate -Type CodeSigningCert `
        -Subject "CN=QuickSnap Code Signing, O=Damoxingzhe" `
        -KeyUsage DigitalSignature -KeySpec Signature -KeyExportPolicy Exportable `
        -CertStoreLocation Cert:\CurrentUser\My -HashAlgorithm SHA256 `
        -NotAfter (Get-Date).AddYears(10)

    # Random password so the private key is not stored without protection.
    $chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789"
    $sb = New-Object System.Text.StringBuilder
    for ($i = 0; $i -lt 20; $i++) {
        $sb.Append($chars[(Get-Random -Maximum $chars.Length)]) | Out-Null
    }
    $plain = $sb.ToString()
    $secure = ConvertTo-SecureString -String $plain -AsPlainText -Force
    Export-PfxCertificate -Cert $cert -FilePath $PfxOut -Password $secure | Out-Null
    Export-Certificate -Cert $cert -FilePath ([System.IO.Path]::ChangeExtension($PfxOut, ".cer")) -Type CERT | Out-Null

    Write-Host "Created self-signed code-signing certificate:"
    Write-Host ("  Subject : " + $cert.Subject)
    Write-Host ("  Thumb   : " + $cert.Thumbprint)
    Write-Host ("  ValidTo : " + $cert.NotAfter)
    Write-Host ("  PFX     : " + (Resolve-Path $PfxOut).Path)
    Write-Host ("  PFX pw  : " + $plain)
    Write-Host "  NOTE: self-signed certificates are only trusted where the .cer is"
    Write-Host "        installed into 'Trusted Root' + 'Trusted Publisher'. For public"
    Write-Host "        distribution use a certificate issued by a trusted CA."
    return $cert
}

function Get-SigningCertificate {
    if ($Pfx) {
        $pwd = $Password
        if (-not $pwd) { $pwd = $env:QS_PFX_PASSWORD }
        if (-not $pwd) { throw "PFX password required: pass -Password or set QS_PFX_PASSWORD." }
        return New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($Pfx, $pwd)
    }
    if ($Thumbprint) {
        $cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Thumbprint -eq $Thumbprint } | Select-Object -First 1
        if (-not $cert) { throw "Certificate $Thumbprint not found in Cert:\CurrentUser\My." }
        return $cert
    }
    if ($NewSelfSigned) { return New-SelfSignedCodeSigningCert }
    throw "No certificate given: use -Pfx, -Thumbprint or -NewSelfSigned."
}

$exe = (Resolve-Path $ExePath).Path
$cert = Get-SigningCertificate
if (-not $cert.HasPrivateKey) { throw "The certificate has no private key; cannot sign." }

Write-Output ("Signing " + $exe)
try {
    $result = Set-AuthenticodeSignature -FilePath $exe -Certificate $cert `
        -HashAlgorithm SHA256 -TimestampServer $TimestampUrl
} catch {
    Write-Warning ("Timestamp server unreachable, signing without timestamp: " + $_.Exception.Message)
    $result = Set-AuthenticodeSignature -FilePath $exe -Certificate $cert -HashAlgorithm SHA256
}

Write-Output ("Signature status : " + $result.Status)
if ($result.Status -ne "Valid") {
    Write-Output ("Message          : " + $result.StatusMessage)
}
