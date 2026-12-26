# AirPodsTray 第三方元件說明

AirPodsTray 專案本身的程式碼及圖稿採用 [MIT 授權](../LICENSE)。Windows x64 免安裝版內附的執行階段和 Windows 元件各有適用條款。使用及轉發時請保留 LICENSE 和整個 licenses 目錄。

## 執行階段

免安裝版採用 .NET 10 與 Windows Desktop Runtime。單檔發佈中的執行階段適用 [Microsoft .NET Library 授權條款](https://dotnet.microsoft.com/en-us/dotnet_library_license.htm)。其他元件的適用範圍請參閱 [Microsoft 對 Windows 版 .NET 的授權說明](https://github.com/dotnet/core/blob/main/license-information-windows.md)。

建置時會從實際採用的套件複製以下原始文件到免安裝版的 `licenses` 目錄。

| 隨附檔案 | 套件來源 |
|---|---|
| `dotnet-LICENSE.txt` | Microsoft.NETCore.App.Runtime.win-x64 的 LICENSE.TXT |
| `dotnet-THIRD-PARTY-NOTICES.txt` | Microsoft.NETCore.App.Runtime.win-x64 的 THIRD-PARTY-NOTICES.TXT |
| `windowsdesktop-LICENSE.txt` | Microsoft.WindowsDesktop.App.Runtime.win-x64 的 LICENSE |

## Windows API

程式透過 [Microsoft.Windows.SDK.NET.Ref](https://www.nuget.org/packages/Microsoft.Windows.SDK.NET.Ref) 提供的 .NET 介面呼叫 Windows 藍牙、音訊與媒體功能。該套件列出的授權請見 [Windows SDK 授權條款](https://learn.microsoft.com/en-us/legal/windows-sdk/license)。

## 參考專案與資料來源

以下列出設計和開發時讀過的實作、核對機型時查閱的資料，以及只做過評估的方案。免安裝版沒有打包這些專案的應用程式或驅動程式。

### 藍牙、音訊與電量顯示

- **AirPodsDesktop** 的 [AppleCP.cpp](https://github.com/SpriteOvO/AirPodsDesktop/blob/main/Source/Core/AppleCP.cpp) 說明廣播來自哪一耳，以及電量、充電、入耳與盒蓋狀態的判讀方式。AirPodsTray 以 C# 自行解析，並用實際收到的廣播核對。另參考 [LowAudioLatency.cpp](https://github.com/SpriteOvO/AirPodsDesktop/blob/main/Source/Core/LowAudioLatency.cpp) 保持音訊通道清醒的思路。AirPodsTray 使用 Windows WASAPI 的靜音旗標，沒有使用原專案的音檔。
- **BatteryHub** 的 [earbuds.rs](https://github.com/BigTiger12688/BatteryHub/blob/4cee65961e93e16ac53742091b872f484bfc58f7/src/windows_devices/earbuds.rs#L198-L216) 分別記錄三個部件的電量回報時間。這有助於處理只戴一耳時，另一耳和充電盒先後停止回報的情形。
- **Wireless Device Battery Monitor** 的 [airpods_protocol.h](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/src/drivers/airpods_protocol.h#L281-L311) 示範如何依訊號強度和封包時間篩選附近的廣播。AirPodsTray 另訂了同型號耳機的來源切換條件。
- **HaloBattery** 的 [AdvertBudsProvider.cs](https://github.com/HeyOkay/HaloBattery/blob/ee15d11bf5a360d84db7ef44b9a38930b18ec0fb/src/HaloBattery.Core/Providers/Vendors/Earbuds/AdvertBudsProvider.cs#L268-L334) 區分即時與過期讀值。AirPodsTray 以灰色虛線環和上次更新時間標示保留的電量。

### 機型與封包資料

下列資料用於交叉核對。機型代碼有記載，並不代表該機型已經過 AirPodsTray 實機測試。

| 核對項目 | 資料來源 |
|---|---|
| 機型名稱、型號與外觀 | Apple 的[辨識 AirPods](https://support.apple.com/zh-tw/109525)及[比較機型](https://www.apple.com/tw/airpods/compare/) |
| 藍牙產品代碼與不同世代對照 | [The Apple Wiki](https://theapplewiki.com/wiki/Bluetooth_PIDs)、[airpods-native-win](https://github.com/Gumko/airpods-native-win)、[airpods-battery-health](https://github.com/chrisjunlee/airpods-battery-health) |
| AirPods 4 降噪款與 AirPods Pro 3 的代碼 | [AirPodsDesktop 討論 #146](https://github.com/SpriteOvO/AirPodsDesktop/issues/146)、[auricle 協定筆記](https://github.com/AlexAli29/auricle/blob/main/docs/PROTOCOL.md)、[airpods-fw](https://github.com/mooons/airpods-fw) |
| 近距離廣播的欄位與電量刻度 | [PodBridge 研究紀錄 #13](https://github.com/bhemsen/PodBridge/issues/13)、[airpods-notify 協定筆記](https://github.com/fischejo/airpods-notify/blob/master/doc/proximity_protocol.md) |

### 介面設計與開發工具

- 設計小卡時使用了 [VoltAgent / Awesome DESIGN.md](https://github.com/VoltAgent/awesome-design-md) 的設計參考庫，最後採用 Apple 風格的電量環。應用程式圖示由 C# 繪製，耳機及充電盒插圖以向量圖稿製作。
- 自動化測試使用 [xUnit.net](https://github.com/xunit/xunit)、[Visual Studio 測試執行器](https://www.nuget.org/packages/xunit.runner.visualstudio)及 [Microsoft VSTest](https://github.com/microsoft/vstest)。建置與封裝使用 GitHub Actions 的 [checkout](https://github.com/actions/checkout)、[setup-dotnet](https://github.com/actions/setup-dotnet)、[upload-artifact](https://github.com/actions/upload-artifact) 與 [download-artifact](https://github.com/actions/download-artifact)，發行流程使用 [GitHub CLI](https://github.com/cli/cli)。

### 評估過但目前未採用的方案

- 曾閱讀 [BatteryHub 的 AAP 文件](https://github.com/BigTiger12688/BatteryHub/blob/4cee65961e93e16ac53742091b872f484bfc58f7/docs/airpods-aap.en.md) 和 [Wireless Device Battery Monitor 的 AAP 文件](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/docs/airpods-aap.md)，了解取得更細電量刻度的方法。目前仍讀取藍牙低功耗廣播，電量以 10% 為一格。
- 比較過 [windows-rs](https://github.com/microsoft/windows-rs) 與 [Tauri](https://v2.tauri.app/distribute/windows-installer/) 的 Windows 開發及封裝方式，最後保留 C# 和 Windows Forms。
- 曾評估 [Velopack](https://github.com/velopack/velopack)。為保留現有免安裝版，程式直接查詢 [GitHub Releases API](https://docs.github.com/en/rest/releases/releases#get-the-latest-release)，利用 .NET 內建功能下載及核對更新包。
