# 🎬 Conversor de Filmes (MKV / MP4)

Ferramenta com **interface gráfica desktop (WPF / C# / .NET 8)** usando **FFmpeg** e **FFprobe** para limpar faixas de áudio e legendas em excesso em segundos (**sem re-renderização**) ou converter/comprimir filmes para Smart TVs usando **CPU ou GPU**.

---

<img width="1244" height="908" alt="Captura de tela 2026-12-03 193926" src="https://github.com/user-attachments/assets/9294185e-2476-4955-87db-f7df7367c8db" />





## 🖥️ Interface Gráfica (WPF / .NET 8)

### ✨ Funcionalidades

* **⚡ Modo Rápido por padrão (Sem re-renderizar vídeo — `-c:v copy`):**
  * Remove áudios e legendas excedentes sem recodificar o vídeo — mantém **100% da qualidade original** e termina em **segundos a poucos minutos**.
  * Escolha independente para áudio: copiar original (`-c:a copy`) ou converter para `AAC Estéreo` (ideal para TVs Samsung que não aceitam DTS/EAC3).
* **📦 Formato de saída configurável (MKV ou MP4):**
  * **MKV (`.mkv` — padrão):** limpeza ultra-rápida preservando qualquer legenda intacta (`-c:s copy`), incluindo legendas *bitmap* (`PGS`/`VobSub`).
  * **MP4 (`.mp4`):** máxima compatibilidade com Smart TVs, convertendo legendas de texto para `mov_text`, adicionando `+faststart` e `-tag:v hvc1` para vídeos HEVC.
  * Proteção automática contra sobrescrita (ao salvar `.mkv` na mesma pasta de origem, gera `*_limpo.mkv`).
* **🎮 Detecção automática de GPU (CPU vs GPU na re-renderização):**
  * Ao abrir, verifica automaticamente compatibilidade real com **NVIDIA NVENC (`h264_nvenc`)**, **AMD AMF (`h264_amf`)** e **Intel QuickSync (`h264_qsv`)**, permitindo escolher **GPU ou CPU (`libx264`)** quando quiser reduzir tamanho/re-renderizar.
* **🗣️ Filtragem de idiomas + Seletor manual de faixas:**
  * Filtros rápidos para **Português**, **Inglês**, **Espanhol**, códigos extras ou manter todos, além do botão **Faixas** em cada filme para escolher exatamente quais trilhas manter.
* **✂️ Corte automático de créditos (Skip Credits):**
  * Remove os últimos N segundos (padrão: `180s` = 3 min), funcionando tanto no modo rápido (corte no *keyframe* em segundos) quanto com re-renderização exata opcional.
* **🖥️ Desligamento automático seguro:**
  * Opcional (desmarcado por padrão) com janela de contagem regressiva de 30s e botão para **Cancelar Desligamento**.
* **📂 Drag & Drop, Progresso em Tempo Real e Detecção do FFmpeg:**
  * Arraste pastas ou `.mkv` direto para a janela, acompanhe `%`, velocidade (`x`), `ETA` e logs integrados. Localiza automaticamente `ffmpeg.exe` e `ffprobe.exe` no `PATH` ou em `C:\ffmpeg\bin`.

### 🚀 Como abrir

1. Ter **FFmpeg / FFprobe** instalados (ex.: `C:\ffmpeg\bin` ou no `PATH`) e **.NET 8 Desktop Runtime / SDK**.
2. Dê um clique duplo em **`AbrirConversor.bat`** (compila automaticamente na primeira vez e abre a janela).
   * Ou execute pelo terminal:
     ```powershell
     dotnet run --project ConversorFilmes.App\ConversorFilmes.App.csproj
     ```
