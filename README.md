<h1 align="center">
  <img src="docs/cover.jpg" width="100%" alt="AirPodsTray — AirPods battery for Windows">
</h1>

AirPodsTray 是一個常駐在 Windows 系統匣的 AirPods 電量小工具。

[下載最新正式版（Windows x64）](https://github.com/kouki-arc/AirPodsTray/releases/latest) · [首次使用](#下載與首次使用) · [已知限制](#已知限制)

我原本只是做給自己用的。平常用電腦時，我想瞄一眼就知道左右耳和充電盒還有多少電，拿下耳機時也希望音樂能自動暫停。後來想想，或許也有人需要，就把它整理出來分享。

**AirPodsTray 的程式碼全由 AI 撰寫。** 第一版由 Claude Code 開發，後續由 Codex 接手修改、除錯和補上測試。我負責提出需求、決定介面和操作方式，再用自己的 AirPods 實測，遇到問題就回報給 AI 修改。

**這個專案沒有固定的更新計畫。** 之後如果我自己遇到問題或有新需求，可能會再改，也可能就停在這個版本。歡迎回報問題，但我不一定有時間回覆或修正。

*A lightweight Windows tray app that shows AirPods battery levels, pauses media when you take an earbud out, and can keep the Bluetooth audio link awake. The interface is in Traditional Chinese. Claude Code and Codex wrote all the app code. I chose the features and design and tested the app with my own AirPods. This is a personal project and may not receive further updates.*

## 功能

![淺色電量小卡](docs/flyout.png) ![深色電量小卡](docs/flyout-dark.png)

- **電量**：系統匣優先顯示未充電耳機中較低的電量，20% 以下變紅。左鍵打開小卡，分別查看左耳、右耳和充電盒。閃電表示正在充電，`--` 表示電量未知。
- **自動暫停**　偵測到拿下耳機後暫停播放，5 分鐘內戴回會嘗試續播。只有 AirPods 是電腦目前的輸出裝置時才會動作。
- **開蓋顯示**　收到雙耳在盒內的開蓋廣播後會顯示小卡，不會搶走鍵盤焦點。
- **低電量通知**　耳機電量降到 20% 或以下時提醒。
- **自動檢查更新**　有新版會先通知，按「更新」才下載並重開。可隨時關閉。
- **防止喚醒延遲**（預設關閉）：安靜一陣子後再播聲音，如果開頭會被吃掉，可以打開。

點選小卡右上角的「⋯」或在系統匣圖示按右鍵，就能切換上述功能與開機自動啟動。按 Esc 可從診斷頁返回設定、回到電量卡，再按一次收起。

![小卡設定](docs/settings.png)

## 需求

- Windows 10 2004（19041）以上，x64
- 支援藍牙低功耗的藍牙接收器
- 已經在 Windows 配對過的 AirPods

## 下載與首次使用

1. 到 [GitHub Releases](https://github.com/kouki-arc/AirPodsTray/releases/latest)，從 Assets 下載 `AirPodsTray-v版本號-win-x64.zip`。標記為 Pre-release 的版本供測試使用。
2. 將整個 ZIP 解壓到固定資料夾，保留 `LICENSE` 和 `licenses` 目錄，再執行 `AirPodsTray.exe`。免安裝版已內含 .NET 10 桌面執行階段。
3. 第一次手動開啟且沒有既有設定時，程式會嘗試顯示一次 Windows 提示。即使通知被停用，仍可展開工作列的「^」，點一下系統匣圖示查看電量。若程式已在執行，再點開捷徑也會顯示小卡。
4. 在 Windows 完成藍牙配對後，打開充電盒或戴上耳機。程式會比對配對資料與附近的藍牙廣播，不用手動綁定。

## 查看版本與回報問題

在系統匣圖示按右鍵選「關於與診斷」，或從小卡的「⋯」進入設定，再點右上角的「關於與診斷」。右上角會顯示版本號，包含候選版編號。

![診斷預覽，使用模擬電量](docs/about.png) ![深色診斷預覽](docs/about-dark.png)

重現問題後按「重新整理」，確認畫面上的資料再選「複製診斷資訊」。複製的是目前預覽的版本和七列資料。耳機只顯示內建機型名稱，即時電量不包含舊值。程式不會自動送出回報。分享前可先貼到記事本確認，另附發生時間、操作順序、預期和實際結果。請勿直接公開原始錯誤紀錄。

## 設定、更新與移除

設定預設存在程式旁的 `settings.ini`。資料夾或原檔拒絕寫入時，程式會嘗試改存至 `%LOCALAPPDATA%\AirPodsTray\Profiles\<資料夾代碼>\settings.ini` 並提示。每個安裝位置分開儲存，原路徑更新後會繼續優先使用已建立的個人設定。若只是暫時鎖檔，先解除占用再儲存即可。程式資料夾可寫時，錯誤紀錄位於旁邊的 `error.log`。

- **自動檢查**　預設開啟。啟動約一分鐘後會向 GitHub 查詢最新正式版，持續執行時每 24 小時再查一次。連線失敗會延後 3 小時重試。可以在設定或右鍵選單關閉「自動檢查更新」，也能隨時按「檢查更新」。
- **安裝更新**　收到通知後，從右鍵選單或設定查看版本。按「稍後」不下載。按「更新」才會下載，下載中可取消。程式會核對 GitHub 提供的 SHA-256、封裝內容和版本，再替換程式與授權文件並重開。新版無法正常啟動時會嘗試還原。請保留原本的 EXE 名稱並使用可寫入的資料夾。
- **手動更新**　舊版沒有更新功能，或自動安裝失敗時，先在系統匣按右鍵選擇「結束」。保留 `settings.ini`，把新版 ZIP 中的 `AirPodsTray.exe`、`LICENSE` 和 `licenses` 目錄放回原資料夾後啟動，再開啟「關於與診斷」核對版本。
- **移除**　關閉「開機自動啟動」，在系統匣選「結束」，再移除解壓的程式檔案。若不再需要設定和紀錄，可移除該份 `settings.ini` 與 `error.log`。首次提示的空白標記為 `%LOCALAPPDATA%\AirPodsTray\welcome.seen`。若有多份免安裝版，請保留其他版本仍在使用的個人設定和共用標記。

## 常見問題

**工作列沒有圖示？** 展開隱藏圖示，或再執行一次程式叫出小卡。要結束常駐請使用右鍵選單。

**已配對但看不到電量？** 先看小卡提示。若無法使用藍牙，請確認已開啟藍牙且系統允許掃描。若沒有訊號，請打開充電盒或戴上耳機。新配對資料最遲約一分鐘會重讀。

**另一耳顯示灰色虛線？** 那是上一次收到的電量。診斷頁只列即時電量，因此該欄可能是 `--`。

**為什麼沒有續播？** 請確認 Windows 預設輸出仍是同一副 AirPods。只有程式先前暫停的媒體、在五分鐘內恢復原配戴數時才會嘗試續播。斷線或換機會清除待續播紀錄。

**設定存不下來？** 若檔案正被占用，先解除占用再變更選項。若程式和個人資料夾都無法寫入，這次變更只會在目前執行期間有效。

## 機型與電量顯示

電量小卡會依機型切換內建插圖。AirPods 1 和 2 共用長柄圖，AirPods 4 兩款共用一組，AirPods Pro 2 的 Lightning 和 USB-C 版也共用一組。下圖使用模擬電量，實機驗證範圍見下方「已知限制」。

![六組機型圖示](docs/models.png)

左耳、右耳和充電盒各自記錄最後回報的時間。實線環表示本次收到的電量。當廣播缺少其中一項電量時，小卡會改用**灰色虛線環**，並在讀值下方標示上次收到的本機時間。每段代表 10%。系統匣數字和低電量通知只使用即時讀值。

例如下圖只有左耳持續回報，系統匣會顯示 80。右耳與充電盒的舊讀值各保留最多 30 分鐘，逾時或從未收到過電量就顯示 `--`。整副耳機 30 秒沒有訊號或切換到另一副時，會清除舊讀值。

![單耳使用時的電量小卡](docs/cached-case.png) ![單耳使用時的深色小卡](docs/cached-case-dark.png)

## 關於「防止喚醒延遲」

作法是持續播放無聲音訊，讓藍牙音訊通道不休眠。

- 它只改善「安靜後開頭慢半拍」，**不會**降低遊戲或影片的固定延遲。
- 只在戴著 AirPods、且 AirPods 是目前輸出裝置時播放。
- 播放期間電腦不會自動睡眠，耳機也會稍微耗電。

關閉時，這支程式不會建立任何音訊串流。

## 已知限制

- 實機只用 AirPods Pro 2（USB-C）測試過。
- 目前辨識 AirPods 1 至 4（含 4 主動式降噪款）和 AirPods Pro 1 至 3。AirPods Max 和未識別的型號不會套用左右耳電量格式。
- 電量以 10% 為一格，這是 AirPods 廣播本身的精度。
- 拿下耳機後需要連續兩筆一致的配戴廣播才會暫停。訊號間隔較長時可能等數秒。
- 充電盒電量要等廣播提供新讀值才會更新。開蓋後若仍顯示舊時間，可將耳機放回盒中再開蓋。
- 同型號的廣播交錯時，程式會優先保留目前的來源。若原來源至少 5 秒沒有訊號，且新來源連續兩次回報的間隔不超過 5 秒，就會重新判斷配戴狀態。切換來源時會清除舊電量與待續播紀錄。
- 廣播位址只在本次追蹤期間用來區分封包，無法證明耳機的所有權。初次收到別人的同型號耳機、無法區分來源或位址輪替時，仍可能誤判或短暫延遲。

## 建置與測試

使用 Windows 與 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)，從專案根目錄執行以下命令。Portable 設定會將 Windows x64 單一執行檔和授權文件輸出到 `app\publish`。

```powershell
dotnet test tests -c Release
dotnet publish src -c Release -p:PublishProfile=Portable
.\scripts\Test-Portable.ps1
```

將日常使用的版本放在輸出目錄以外，避免重新建置時覆蓋執行中的檔案。檢查程式會在檔案缺漏、為空或夾帶其他檔案時報錯。只封裝通過檢查的 `app\publish` 內容，並依[驗收清單](docs/verification.md)檢查實機行為。

## 隱私

在本機處理藍牙廣播、配對資料、音訊輸出及媒體狀態。診斷預覽不包含個人路徑、裝置暱稱、藍牙位址、媒體內容或原始日誌。只有主動按下複製時才會寫入系統剪貼簿。檢查更新會向 GitHub 取得公開的發行資訊，確認更新後才會連線下載。請求不包含裝置名稱、藍牙位址、電量、媒體、設定或診斷紀錄。若不希望程式主動連線，可關閉「自動檢查更新」。

## 授權

本專案採用 [MIT 授權](LICENSE)。應用程式圖示以 C# 繪製，機型圖以向量圖稿製作。免安裝版內含的 .NET 與 Windows 元件另見[第三方元件說明](docs/third-party.md)。

## 參考專案與致謝

我原本用的是 [AirPodsDesktop](https://github.com/SpriteOvO/AirPodsDesktop)。AirPodsTray 參考了它的[藍牙廣播解析](https://github.com/SpriteOvO/AirPodsDesktop/blob/main/Source/Core/AppleCP.cpp)，用來分辨左右耳、讀取電量，以及判斷充電、配戴和開蓋狀態。防止喚醒延遲的功能也參考了它[用無聲音訊保持連線](https://github.com/SpriteOvO/AirPodsDesktop/blob/main/Source/Core/LowAudioLatency.cpp)的做法。謝謝原作者和參與研究的開發者。

後來處理單耳放回盒內、電量停止更新，以及附近有多副耳機的情況時，也參考了這些專案。

| 專案 | 參考內容 |
|---|---|
| [BatteryHub](https://github.com/BigTiger12688/BatteryHub) | 分別記錄左右耳和充電盒最後一次收到電量的時間。 |
| [Wireless Device Battery Monitor](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor) | 比較廣播訊號強度與收到封包的時間，篩掉過弱或過期的訊號。 |
| [HaloBattery](https://github.com/HeyOkay/HaloBattery) | 用灰色區分舊讀值與即時電量。AirPodsTray 另外加了虛線環和上次更新時間。 |

電量小卡的設計參考了 [VoltAgent 的 Awesome DESIGN.md](https://github.com/VoltAgent/awesome-design-md) 整理的 Apple 設計風格。小卡裡的耳機和充電盒插圖是為這個專案繪製的。首頁封面以專案圖示和小卡為參考，由 ChatGPT 生成。

AirPodsTray 以 C# 實作。[詳細參考清單](docs/third-party.md#參考專案與資料來源)列出了參考的原始碼、機型對照資料和評估過的其他方案。

本專案與 Apple Inc. 無關。AirPods 是 Apple Inc. 的商標。
