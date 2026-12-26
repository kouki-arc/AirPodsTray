# AirPodsTray 第三方元件說明

AirPodsTray 自行撰寫的程式碼及圖稿採用 [MIT 授權](../LICENSE)。Windows x64 免安裝版內附的執行階段和 Windows 元件各有適用條款。使用及轉發時請保留 LICENSE 和整個 licenses 目錄。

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

## 研究參考

藍牙封包欄位參考 [AirPodsDesktop](https://github.com/SpriteOvO/AirPodsDesktop) 的研究。此專案自行實作解析邏輯，沒有打包 AirPodsDesktop 的執行檔。
