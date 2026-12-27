# Local Windows x64 runtime. No admin rights, global PATH change or cloud key.
$ErrorActionPreference = 'Stop'
$homePath = Join-Path $env:LOCALAPPDATA 'ReplenishAI'
New-Item -ItemType Directory -Path $homePath -Force | Out-Null
function Get-VerifiedArtifact([string] $Url, [string] $Name, [string] $Sha256) {
    $target = Join-Path $homePath $Name
    if (-not (Test-Path -LiteralPath $target)) {
        $partial = "$target.partial"
        curl.exe -fLsS --retry 2 -o $partial $Url
        if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath $partial).Hash -ne $Sha256) {
            throw "Téléchargement ou empreinte non valide pour $Name"
        }
        Move-Item -LiteralPath $partial -Destination $target
    }
    if ((Get-FileHash -LiteralPath $target).Hash -ne $Sha256) {
        throw "Fichier existant différent. Vérifier $target"
    }
    return $target
}
$zip = Get-VerifiedArtifact 'https://github.com/ggml-org/llama.cpp/releases/download/b13735/llama-b13735-bin-win-cpu-x64.zip' 'llama.zip' '00c6c040dd4937e81dd1a0c9960a2e7c26d6b72eb80c0c69d4c42e1f679c21fc'
$model = Get-VerifiedArtifact 'https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF/resolve/main/qwen2.5-1.5b-instruct-q4_k_m.gguf' 'qwen.gguf' '6a1a2eb6d15622bf3c96857206351ba97e1af16c30d7a74ee38970e434e9407e'
$runtime = Join-Path $homePath 'runtime'
if (-not (Test-Path -LiteralPath (Join-Path $runtime 'llama-server.exe'))) {
    Expand-Archive -LiteralPath $zip -DestinationPath $runtime
}
Write-Output "Adversaire disponible dans $homePath"
