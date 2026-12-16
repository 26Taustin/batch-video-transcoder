# Batch Video Transcoder

English | [简体中文](README.zh-CN.md)

![Workflow illustration, not a UI screenshot](docs/overview.svg)

Convert folders of videos to configurable H.264/AAC MP4 presets in a Windows desktop app. Preview the job list, select output variants and keep the original media unchanged.

## Features
- Drag-and-drop folders; horizontal/vertical videos keep their aspect ratio.
- Separate normal-video and square-video presets; configurable sizes, bitrates and output suffixes.
- NVIDIA NVENC detection with CPU fallback on supported encoder failures.
- Skips existing output files, verifies successful output and supports cancellation.

## Requirements and quick start
64-bit Windows 10/11 with .NET Framework 4.x C# compiler and PowerShell. Install your own FFmpeg and put ffmpeg.exe in this repository directory. FFmpeg is not included. Interface: Chinese.

Download and extract this repository's source, then open PowerShell in its directory.

```powershell
powershell -NoProfile -File .\build.ps1
& ".\视频批量转码助手.exe"
```

Build from source inside the project directory. The resulting executable and ffmpeg.exe must be in the same folder. There is no dependency on a third-party converter installation.

## User guide
1. Drag one or more folders into the window and review the discovered files.
2. Choose a common output directory and select the desired presets.
3. Review the planned dimensions and filenames, then start exporting.
4. Wait for the green completed state; a stopped or failed batch is shown separately. Use Clear List before the next batch.

## Limitations
Default preset names are labels: 720 means long edge <=1080 and short edge <=720; 2160 means long edge <=2160. Small videos are not enlarged. Square videos use only the square preset. Files with an existing output path are skipped even if settings have changed; choose a new suffix/output folder to reprocess. Transcoding is sequential.

## Data and privacy
All media processing is local. No accounts, business configuration, samples or media are shipped. Runtime settings and logs are ignored by Git. Automated media tests generate their own synthetic input.

## Tests
```powershell
& ".\视频批量转码助手.exe" --self-test "$PWD\test-output"
```

Release verification: Build succeeded and 53 assertions passed, including synthetic-video encoding, GPU/CPU paths, output verification and cancellation. Automated tests are not a claim of complete manual acceptance on every computer.

## Introduction and contributions
See the ready-to-use [bilingual project introduction](docs/INTRODUCTION.md). Use fictional reproductions when reporting issues; never attach real media, credentials, databases or private logs.

## License
Original tool code is released under the [MIT License](LICENSE). External dependencies retain their own licenses; see [third-party notices](THIRD_PARTY_NOTICES.md).
