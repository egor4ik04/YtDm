# YtDm

Кроссплатформенный загрузчик видео с YouTube: GUI на **Avalonia**, движок —
**yt-dlp**, автообновления — **Velopack** (через GitHub Releases).

Наследник старого batch-меню (репозиторий [`yt-dlp-menu`](https://github.com/egor4ik04/yt-dlp-menu)):
те же возможности, но в окне, с прогресс-баром и автообновлениями.

## Что умеет

- **Скачать видео** — качество (максимальное / до 4K / 2K / 1080p / 720p / 480p / 360p),
  контейнер (как есть / MP4 / MKV / WEBM);
- **Только аудио** — без перекодирования («как есть») или в MP3 / M4A / WAV / FLAC / OPUS;
- **Только превью** — миниатюра видео, с конвертацией в JPG / PNG / WEBP;
- **Показать / скачать субтитры** — обычные, автоматические или оба типа;
  языки (например `ru,en`), формат SRT / VTT / TTML / best;
- **Видео + обычные / автоматические субтитры** — субтитры встраиваются в файл;
- **Показать доступные форматы** видео/аудио (`yt-dlp -F`);
- прогресс-бар и живой вывод yt-dlp прямо в окне;
- **автообновления**: при запуске проверяет фид GitHub Releases, скачивает
  дельта-пакет с прогрессом, кнопка «Обновить и перезапустить».

## Установка

### Windows

Скачайте **`ytdm-win-Setup.exe`** из [Releases](https://github.com/egor4ik04/YtDm/releases)
и запустите. Устанавливается в `%LocalAppData%\YtDm` (per-user, права админа
не нужны). Обновления — автоматически через само приложение.

### Linux

Скачайте **`ytdm.AppImage`** из [Releases](https://github.com/egor4ik04/YtDm/releases),
сделайте исполняемым и запустите:

```bash
chmod +x ytdm.AppImage
./ytdm.AppImage
```

AppImage переносимый и сам обновляется — работает на любом дистрибутиве
(отдельные пакеты .deb/.rpm не собираются).

## Нужен yt-dlp (и ffmpeg)

YtDm — оболочка над yt-dlp: сам движок в приложение **не входит**.
Порядок поиска `yt-dlp`:

1. каталог инструментов юзера: `%AppData%\YtDm\tools\` (Windows) /
   `~/.local/share/YtDm/tools/` (Linux);
2. системный `PATH`.

**ffmpeg** нужен для склейки видео+аудио и перекодирования — его приложение
берёт из того же каталога инструментов или из `PATH`.

Как установить:

- **Windows**: `winget install --id yt-dlp.yt-dlp` и `winget install --id Gyan.FFmpeg`
  (или scoop/choco), либо скачайте `yt-dlp.exe` и `ffmpeg.exe` из Releases
  проектов [yt-dlp](https://github.com/yt-dlp/yt-dlp) /
  [ffmpeg](https://github.com/BtbN/FFmpeg-Builds) и положите в
  `%AppData%\YtDm\tools\`;
- **Linux**: пакетный менеджер (`sudo apt install yt-dlp ffmpeg`,
  `sudo pacman -S yt-dlp ffmpeg`, `sudo dnf install yt-dlp ffmpeg` — название
  может отличаться) либо бинарники в `~/.local/share/YtDm/tools/`.

## Пути и настройки

- **Данные и настройки** (обновления их не трогают): `%AppData%\YtDm` (Windows) /
  `~/.local/share/YtDm` (Linux);
- **Загрузки**: по умолчанию `<профиль>\Downloads\YtDm` (подпапки `video`,
  `audio`, `thumbs`, `subs`);
- кнопка **«Настройки»**: папка загрузок (выбор папки) и языки субтитров.

## Сборка из исходников

Нужен **.NET 10 SDK** или новее.

```bash
dotnet build YtDm.slnx          # сборка решения
dotnet run --project src/YtDm.App   # запуск GUI
```

Режим разработки: yt-dlp также ищется в `tools\` рядом с корнем репозитория
(поиск идёт вверх от каталога сборки) — удобно запускать из `bin\Debug`.

## Релизы

Публикуются автоматически: push тега `v*` (например `v0.1.0`) запускает
GitHub Actions (`.github/workflows/release.yml`), который собирает `win-x64`
и `linux-x64`, пакует через Velopack и создаёт GitHub Release
(`ytdm-win-Setup.exe`, `ytdm.AppImage`, метаданные обновлений). Версия
приложения = имя тега без префикса `v`.