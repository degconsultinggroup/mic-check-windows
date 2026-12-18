# Mic Check for Windows

Find a microphone level that works when you sit back, lean in, or emphasize a word. Mic Check walks you through a 25-second voice check and shows how loud each position was.

[Download Mic Check for Windows x64](https://github.com/degconsultinggroup/mic-check-windows/releases/latest/download/MicCheck-win-x64.zip) · [Release notes and checksums](https://github.com/degconsultinggroup/mic-check-windows/releases/latest)

Extract the ZIP and open **MicCheck.exe** on Windows 10 or 11 x64. The portable build includes .NET. It is unsigned, so Windows may show a publisher warning.

## Check your microphone

1. Select a recording device. The meter starts on the Windows default input when available.
2. Click **Start voice check**. Stay quiet for four seconds.
3. Talk at your usual distance for eight seconds. Lean a little closer for six seconds. Move back and emphasize a few words for seven seconds.
4. Read the room, voice and peak levels. If the app suggests a change, **Apply** sets the displayed Windows input level. Repeat the check to confirm it works for your setup.

**Restore** returns the selected input to its volume and mute state from the first time it was opened in this session. It may unmute your microphone. Windows input changes affect other applications and persist after closing Mic Check. **Stop meter** releases the microphone.

## Reading the meter

The teal bar shows RMS level and the white marker shows peaks. Levels use dBFS, with digital full scale at 0. The max and near-clip count accumulate until you reset peaks, start a check or change inputs. Samples at or above 99.9% of full scale count as near clipping. Analog overload can happen earlier.

The Windows input value in dB is a control setting. A recommendation of −10 dB means set that level once. It does not mean subtract 10 dB.

The app analyzes 50 ms blocks, using the strongest channel so unused inputs do not dilute the measurement. It estimates the room level from the quiet step and filters out pauses. It aims for typical speech around −22 dBFS, recurring loud peaks around −9 dBFS and at least 4 dB of transient headroom. A tolerance band avoids small adjustments. Each change is limited to 6 dB up or 12 dB down, rounded to the reported device step. These are heuristics. The app cannot distinguish speech from other loud sounds.

## Device support

Mic Check uses Windows shared-mode WASAPI and selects by endpoint ID. It works with standard Windows recording inputs including built-in, webcam, USB, headset, audio interface and virtual microphones. Live testing covered an EPOS B20 and a NexiGo N660P webcam. Simulated tests cover mono, stereo and eight-channel signals.

- Use **Refresh** after plugging in a device. A disconnected input stops the meter. Select the intended device again if necessary.
- If the meter cannot start, check Windows microphone privacy settings for desktop apps and close applications using exclusive mode. Bluetooth headsets may switch profiles when recording begins.
- The format is the capture stream, not the converter bit depth. ASIO-only devices need a Windows recording endpoint. On multichannel interfaces, silence other active sources first.
- Some drivers have fixed gain or expose only software attenuation. Use the physical gain knob if the driver rejects changes. Hardware switches, pickup patterns, vendor DSP and phantom power stay under device control.
- Automatic gain, noise gates and other processing can change the readings. If Windows gain changes during the check, the app discards the recommendation. A very low room reading can reflect a noise gate.

## Privacy

Audio is processed in memory on the computer. The app saves no recordings, sends no network requests and has no analytics. The meter is active while the window is minimized unless stopped.

## Build and test

Use the .NET 10 SDK on Windows.

```powershell
dotnet run --project MicCheck.csproj
dotnet run --project tests
dotnet run --project tests -- --live
./package.ps1
```

The optional live test opens each active recording endpoint briefly without writing volume or mute. Add `--full` for the timed prompts on the initial device. The packaging script builds the self-contained x64 ZIP and checksum under `publish`.

## License

[MIT](LICENSE). Audio capture uses [NAudio](https://github.com/naudio/NAudio) under its [MIT license](NAudio-LICENSE.txt).
