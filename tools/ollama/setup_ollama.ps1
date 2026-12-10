# Creates the local models the game's llm_config.json points to (needs Ollama: https://ollama.com).
#   powershell -ExecutionPolicy Bypass -File tools/ollama/setup_ollama.ps1
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
ollama pull qwen2.5:7b
ollama create magerit-plot -f (Join-Path $here "plot.Modelfile")
ollama pull qwen2.5:1.5b
ollama create magerit-fast -f (Join-Path $here "fast.Modelfile")
ollama create magerit-chat -f (Join-Path $here "chat.Modelfile")
ollama list
# Keep the models in memory for an hour: reloading one from disk took ~3 minutes on the team laptop.
[Environment]::SetEnvironmentVariable("OLLAMA_KEEP_ALIVE", "60m", "User")
Write-Host "Restart Ollama (quit it from the tray and open it again) so OLLAMA_KEEP_ALIVE takes effect."
