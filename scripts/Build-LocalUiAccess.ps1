param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+$')]
    [string]$Version,

    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9a-fA-F]{40}$')]
    [string]$CertificateThumbprint
)

$ErrorActionPreference = 'Stop'
$certificate = Get-Item -LiteralPath "Cert:\CurrentUser\My\$CertificateThumbprint"
$codeSigningOid = '1.3.6.1.5.5.7.3.3'
if (!$certificate.HasPrivateKey -or
    $codeSigningOid -notin $certificate.EnhancedKeyUsageList.ObjectId -or
    (Get-Date) -lt $certificate.NotBefore -or (Get-Date) -ge $certificate.NotAfter) {
    throw 'Informe um certificado válido de assinatura de código com chave privada acessível.'
}

$root = Split-Path -Parent $PSScriptRoot
$buildDir = Join-Path $root "artifacts/local-uiaccess-$Version"
$publishDir = Join-Path $buildDir 'publish'
$manifestPath = Join-Path $buildDir 'app.manifest'
if (Test-Path -LiteralPath $buildDir) {
    throw "A pasta de saída já existe: $buildDir. Preserve ou mova o artefato anterior antes de gerar outro."
}

[xml]$manifest = Get-Content -LiteralPath (Join-Path $root 'app.manifest') -Raw
$executionLevel = $manifest.SelectSingleNode(
    "//*[local-name()='requestedExecutionLevel' and namespace-uri()='urn:schemas-microsoft-com:asm.v3']"
)
if ($null -eq $executionLevel -or $executionLevel.GetAttribute('level') -ne 'asInvoker' -or
    $executionLevel.GetAttribute('uiAccess') -ne 'false') {
    throw 'O manifesto padrão deve usar asInvoker e uiAccess=false.'
}

New-Item -ItemType Directory -Path $buildDir | Out-Null
$executionLevel.SetAttribute('uiAccess', 'true')
$manifest.Save($manifestPath)

# A interface WPF usa arquivos de conteúdo ao lado do assembly.
$publishArgs = @(
    'publish', (Join-Path $root 'ShadeFlow.csproj'), '-c', 'Release', '-r', 'win-x64',
    '--self-contained', 'false', '-p:PublishSingleFile=false',
    "-p:ApplicationManifest=$manifestPath", "-p:Version=$Version",
    "-p:AssemblyVersion=$Version.0", "-p:FileVersion=$Version.0",
    "-p:InformationalVersion=$Version-local-uiaccess", '-o', $publishDir, '--nologo'
)
& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar a versão local com UIAccess.' }

$executable = Join-Path $publishDir 'ShadeFlow.exe'
$signature = Set-AuthenticodeSignature -LiteralPath $executable -Certificate $certificate -HashAlgorithm SHA256
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Thumbprint -ne $CertificateThumbprint) {
    throw "O Windows não validou a assinatura de $executable. $($signature.StatusMessage)"
}

Write-Output "Pacote local assinado: $publishDir"
