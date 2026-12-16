# WindowsAudioProfile
An application to allow switching audio settings easily with a keyboard hotkey (Win + Alt + Num). 

This was created because existing applciations never implemented this for the Format (sample rate, bit depth), Audio Enhancements (such as APO EQ), and Spatial Audio. Particularly the spatial audio was difficult to implement. It is set through the Windows spatial sound API (`SpatialAudioDeviceConfiguration`), which needs Windows 10 version 1809 or later. Windows Sonic, DTS Headphone:X and Off have been tested on Windows 11; Dolby Atmos has not been tested yet. Windows only allows spatial audio on stereo at 44.1 or 48 kHz, so it cannot be combined with a higher sample rate or surround.

## Settings Window
<img width="806" height="613" alt="Schermafbeelding 2026-06-21 231336" src="https://github.com/user-attachments/assets/1feb50be-5acc-4766-986c-7265a30841e4" />

## Tray Icon showing profile number
<img width="46" height="55" alt="Schermafbeelding 2026-06-21 231208" src="https://github.com/user-attachments/assets/aa8bbb33-18a7-4523-9eae-65a8ed48e21d" />

## Notification showing the applied settings after hotkey activation
<img width="359" height="250" alt="Schermafbeelding 2026-06-21 230602" src="https://github.com/user-attachments/assets/db59a605-5060-4bd5-b00e-5bb6e249f133" />
