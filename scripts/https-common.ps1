#Requires -Version 7

function Test-LocalhostDevelopmentCertificate(
    [Security.Cryptography.X509Certificates.X509Certificate2] $Certificate
) {
    $now = [DateTime]::UtcNow
    if (-not $Certificate.HasPrivateKey -or $Certificate.NotBefore.ToUniversalTime() -gt $now -or
        $Certificate.NotAfter.ToUniversalTime() -le $now -or
        '1.3.6.1.4.1.311.84.1.1' -notin $Certificate.Extensions.Oid.Value) {
        return $false
    }

    $san = $Certificate.Extensions['2.5.29.17']
    if ($null -eq $san) { return $false }
    $names = [Security.Cryptography.X509Certificates.X509SubjectAlternativeNameExtension]::new($san.RawData, $san.Critical)
    return 'localhost' -in $names.EnumerateDnsNames()
}

function Get-DevelopmentPfxThumbprint([string] $Path, [string] $Password) {
    $certificate = [Security.Cryptography.X509Certificates.X509Certificate2]::new($Path, $Password,
        [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet)
    try {
        if (-not (Test-LocalhostDevelopmentCertificate $certificate)) {
            throw 'The PFX must contain a current localhost development certificate with a private key.'
        }
        $thumbprint = $certificate.Thumbprint
        if (-not (Test-Path -LiteralPath "Cert:/CurrentUser/Root/$thumbprint")) {
            throw "PFX certificate $thumbprint is not trusted by the current Windows user. Run scripts/https-setup.ps1."
        }
        return $thumbprint
    }
    finally { $certificate.Dispose() }
}

function Get-ServedLocalhostThumbprint([int] $Port) {
    $timeout = [TimeSpan]::FromSeconds(5)
    $client = [Net.Sockets.TcpClient]::new()
    try {
        [void]$client.ConnectAsync([Net.IPAddress]::Loopback, $Port).WaitAsync($timeout).GetAwaiter().GetResult()
        $tls = [Net.Security.SslStream]::new($client.GetStream())
        try {
            # SslStream applies the default Windows trust and hostname checks.
            [void]$tls.AuthenticateAsClientAsync('localhost').WaitAsync($timeout).GetAwaiter().GetResult()
            $leaf = [Security.Cryptography.X509Certificates.X509Certificate2]::new($tls.RemoteCertificate)
            try { return $leaf.Thumbprint } finally { $leaf.Dispose() }
        }
        finally { $tls.Dispose() }
    }
    finally { $client.Dispose() }
}
