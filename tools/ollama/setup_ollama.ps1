$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $scriptDir "..\..")).Path
$projectSettingsPath = Join-Path $repoRoot "unity\ProjectSettings\ProjectSettings.asset"
$projectSettings = Get-Content -Raw $projectSettingsPath

function Get-ProjectSetting([string]$Text, [string]$Name, [string]$DefaultValue) {
    $match = [regex]::Match($Text, "(?m)^\s*${Name}:\s*(.+?)\s*$")
    if ($match.Success) {
        $value = $match.Groups[1].Value.Trim()
        return $value.Trim("'").Trim('"')
    }
    return $DefaultValue
}

$company = Get-ProjectSetting $projectSettings "companyName" "DefaultCompany"
$product = Get-ProjectSetting $projectSettings "productName" "unity"
$persistentDir = Join-Path (Join-Path $env:USERPROFILE "AppData\LocalLow") (Join-Path $company $product)
$configDirs = @(
    $persistentDir,
    (Join-Path $repoRoot "unity\Assets\StreamingAssets"),
    (Join-Path $repoRoot "data\llm")
)

$models = [ordered]@{
    "1" = [pscustomobject]@{ Name = "magerit-fast"; File = "fast.Modelfile"; Detail = "Qwen 2.5 1.5B, short context and lower resource use" }
    "2" = [pscustomobject]@{ Name = "magerit-npc"; File = "npc.Modelfile"; Detail = "Llama 3.2 3B, dialogue" }
    "3" = [pscustomobject]@{ Name = "magerit-chat"; File = "chat.Modelfile"; Detail = "Qwen 2.5 7B, general use and dialogue" }
    "4" = [pscustomobject]@{ Name = "magerit-plot"; File = "plot.Modelfile"; Detail = "Qwen 2.5 7B, long context for plot and cases" }
}

Write-Host ""
Write-Host "Magerit Mystery model and service setup"
Write-Host "Select your available VRAM (recommendations only; Ollama can also run on CPU/system RAM):"
Write-Host "  1. No GPU  -> recommended: magerit-fast"
Write-Host "  2. 1 GB    -> recommended: magerit-fast"
Write-Host "  3. 4 GB    -> recommended: magerit-npc"
Write-Host "  4. 8 GB    -> recommended: magerit-chat"
Write-Host "  5. 12+ GB  -> recommended: magerit-plot"
do { $vramChoice = (Read-Host "VRAM [1-5]").Trim() } until ($vramChoice -in @("1", "2", "3", "4", "5"))
$recommendedChoice = switch ($vramChoice) {
    "1" { "1" }
    "2" { "1" }
    "3" { "2" }
    "4" { "3" }
    "5" { "4" }
}
$recommended = $models[$recommendedChoice]

Write-Host ""
Write-Host "Recommended model: $($recommended.Name) - $($recommended.Detail)"
Write-Host "Choose a model to install; press Enter to accept the recommendation:"
Write-Host "  1. magerit-fast  - Qwen 2.5 1.5B"
Write-Host "  2. magerit-npc   - Llama 3.2 3B"
Write-Host "  3. magerit-chat  - Qwen 2.5 7B, 6K context"
Write-Host "  4. magerit-plot  - Qwen 2.5 7B, 10K context"
Write-Host "  5. None          - offline fallback only"
do {
    $modelChoice = (Read-Host "Model [Enter/$recommendedChoice/1-5]").Trim()
    if ([string]::IsNullOrWhiteSpace($modelChoice)) { $modelChoice = $recommendedChoice }
} until ($modelChoice -in @("1", "2", "3", "4", "5"))
$selectedModel = if ($modelChoice -eq "5") { $null } else { $models[$modelChoice] }

Write-Host ""
do { $cloudChoice = (Read-Host "Enable Cloudflare FLUX.2 klein 4B image generation? [y/N]").Trim().ToLowerInvariant() } until ($cloudChoice -in @("", "y", "yes", "n", "no"))
$enableCloudflare = $cloudChoice -in @("y", "yes")
$cloudAccount = ""
$cloudTokenSecure = $null

Write-Host ""
Write-Host "The setup will update llm_config.json and image_config.json in:"
foreach ($dir in $configDirs) { Write-Host "  $dir" }
if ($selectedModel) {
    Write-Host "The model base will be downloaded and the Ollama model '$($selectedModel.Name)' will be created."
} else {
    Write-Host "No model will be downloaded; all agents will use their offline versions."
}
if (-not $enableCloudflare) { Write-Host "Cloudflare will be disabled; local fallback images will be used." }
do { $confirm = (Read-Host "Continue? [Y/n]").Trim().ToLowerInvariant() } until ($confirm -in @("", "y", "yes", "n", "no"))
if ($confirm -in @("n", "no")) {
    if ($cloudTokenSecure) { $cloudTokenSecure.Dispose() }
    Write-Host "Setup cancelled; no configurations were changed."
    return
}

if ($selectedModel) {
    $ollama = Get-Command ollama -ErrorAction SilentlyContinue
    if (-not $ollama) { throw "Ollama was not found. Install Ollama or choose 'None' to use the offline fallback." }
    $modelfile = Join-Path $scriptDir $selectedModel.File
    if (-not (Test-Path $modelfile)) { throw "Modelfile not found: $modelfile" }
    $fromLine = Get-Content $modelfile | Where-Object { $_ -match "^\s*FROM\s+" } | Select-Object -First 1
    if (-not $fromLine) { throw "The Modelfile does not contain a FROM line: $modelfile" }
    $baseModel = ($fromLine -replace "^\s*FROM\s+", "").Trim()

    Write-Host "Downloading base model '$baseModel'..."
    & $ollama.Source pull $baseModel
    if ($LASTEXITCODE -ne 0) { throw "ollama pull failed with exit code $LASTEXITCODE." }
    Write-Host "Creating '$($selectedModel.Name)'..."
    & $ollama.Source create $selectedModel.Name -f $modelfile
    if ($LASTEXITCODE -ne 0) { throw "ollama create failed with exit code $LASTEXITCODE." }
    [Environment]::SetEnvironmentVariable("OLLAMA_KEEP_ALIVE", "60m", "User")
    $env:OLLAMA_KEEP_ALIVE = "60m"
}

if ($enableCloudflare) {
    do { $cloudAccount = (Read-Host "Cloudflare Account ID").Trim() } until (-not [string]::IsNullOrWhiteSpace($cloudAccount))
    do { $cloudTokenSecure = Read-Host "Cloudflare API token (input hidden)" -AsSecureString } until ($cloudTokenSecure.Length -gt 0)
}

$agentNames = @("plot", "cases", "dialogue", "host", "music")
$agentTimeouts = @{ plot = 300; cases = 900; dialogue = 120; host = 60; music = 60 }
$agentTemperatures = @{ plot = 0.9; cases = 0.9; dialogue = 0.8; host = 1.0; music = 0.3 }
$agentsConfig = [ordered]@{}
foreach ($agent in $agentNames) {
    if ($selectedModel) {
        if ($agent -eq "cases" -and $selectedModel.Name -ne "magerit-plot") {
            $agentsConfig[$agent] = [ordered]@{ provider = "offline" }
        } else {
            $agentsConfig[$agent] = [ordered]@{
                provider = ""
                model = $selectedModel.Name
                timeout_seconds = $agentTimeouts[$agent]
                temperature = $agentTemperatures[$agent]
            }
        }
    } else {
        $agentsConfig[$agent] = [ordered]@{ provider = "offline" }
    }
}

if ($selectedModel) {
    $llmConfig = [ordered]@{
        provider = "ollama"
        api_key = ""
        model = $selectedModel.Name
        base_url = "http://localhost:11434/v1"
        timeout_seconds = 120
        temperature = 0.9
        agents = $agentsConfig
    }
} else {
    $llmConfig = [ordered]@{
        provider = "offline"
        api_key = ""
        model = ""
        base_url = ""
        timeout_seconds = 120
        temperature = 0.9
        agents = $agentsConfig
    }
}

$imageConfig = [ordered]@{
    providers = @(
        [ordered]@{
            name = "Cloudflare FLUX.2 klein 4B"
            type = "cloudflare"
            enabled = $enableCloudflare
            base_url = ""
            api_key = ""
            api_key_env = "CLOUDFLARE_API_TOKEN"
            model = "flux-2-klein-4b"
            max_side = 512
            timeout_seconds = 60
        }
    )
}

$utf8NoBom = [System.Text.UTF8Encoding]::new($false)
foreach ($dir in $configDirs) {
    [System.IO.Directory]::CreateDirectory($dir) | Out-Null
    $llmPath = Join-Path $dir "llm_config.json"
    $imagePath = Join-Path $dir "image_config.json"
    [System.IO.File]::WriteAllText($llmPath, (ConvertTo-Json -InputObject $llmConfig -Depth 20), $utf8NoBom)
    [System.IO.File]::WriteAllText($imagePath, (ConvertTo-Json -InputObject $imageConfig -Depth 20), $utf8NoBom)
}

if ($enableCloudflare) {
    $tokenPtr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($cloudTokenSecure)
    try {
        $cloudToken = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($tokenPtr)
    } finally {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($tokenPtr)
        $cloudTokenSecure.Dispose()
    }
    [Environment]::SetEnvironmentVariable("CLOUDFLARE_ACCOUNT_ID", $cloudAccount, "User")
    [Environment]::SetEnvironmentVariable("CLOUDFLARE_API_TOKEN", $cloudToken, "User")
    $env:CLOUDFLARE_ACCOUNT_ID = $cloudAccount
    $env:CLOUDFLARE_API_TOKEN = $cloudToken
    Remove-Variable cloudToken
}

Write-Host ""
Write-Host "Setup complete."
if ($selectedModel) { Write-Host "Local LLM: $($selectedModel.Name)" } else { Write-Host "LLM: offline fallback" }
if ($enableCloudflare) {
    Write-Host "Images: Cloudflare FLUX enabled (credentials saved as user environment variables)."
    Write-Host "Restart Unity Hub so Unity can read the updated environment variables."
} else {
    Write-Host "Images: FLUX disabled; the game will use local fallback images."
}
Write-Host "Runtime configurations saved to $persistentDir and synchronized with the project."
