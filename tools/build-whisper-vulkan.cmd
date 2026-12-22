@echo off
rem Builds whisper.cpp (same tag as the CPU engine) with the Vulkan backend and installs it to
rem %LOCALAPPDATA%\SpeedwagonSts\engines\whisper-vulkan, where the app picks it up ("GPU 가속").
rem Needs: Vulkan SDK (winget install KhronosGroup.VulkanSDK), VS 2022 Build Tools (C++), git.
rem At run time only the GPU driver's vulkan-1.dll is needed.
setlocal
set TAG=b5907
set ROOT=%LOCALAPPDATA%\SpeedwagonSts
set SRC=%ROOT%\build\whisper.cpp
for /f "usebackq tokens=*" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set VS=%%i
if not defined VS ( echo Visual Studio C++ Build Tools not found & exit /b 1 )
call "%VS%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
if not defined VULKAN_SDK for /f "tokens=2,*" %%a in ('reg query "HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment" /v VULKAN_SDK 2^>nul') do set VULKAN_SDK=%%b
if not defined VULKAN_SDK ( echo Vulkan SDK not found: winget install KhronosGroup.VulkanSDK & exit /b 1 )
set PATH=%VULKAN_SDK%\Bin;%PATH%
if not exist "%SRC%" git clone --depth 1 --branch %TAG% https://github.com/ggml-org/whisper.cpp "%SRC%" || exit /b 1
rem Ninja inside the VS environment: the VS generator fails on ggml-vulkan's nested shader-generator project (MSB6003).
cmake -S "%SRC%" -B "%SRC%\build-vk" -G Ninja -DCMAKE_BUILD_TYPE=Release -DGGML_VULKAN=ON -DWHISPER_BUILD_TESTS=OFF -DWHISPER_SDL2=OFF -DBUILD_SHARED_LIBS=ON || exit /b 1
cmake --build "%SRC%\build-vk" -j %NUMBER_OF_PROCESSORS% --target whisper-server || exit /b 1
if not exist "%ROOT%\engines\whisper-vulkan" mkdir "%ROOT%\engines\whisper-vulkan"
copy /y "%SRC%\build-vk\bin\*" "%ROOT%\engines\whisper-vulkan\" >nul || exit /b 1
echo Installed to %ROOT%\engines\whisper-vulkan
