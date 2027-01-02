# 最後的文明 Windows x64 發布操作

## 玩家

在有寫入權限、路徑較短的獨立本機資料夾使用 Windows 10/11 x64 和 .NET Framework 4.8。雙擊根目錄的「最後的文明.exe」。初次正式發布後可只下載此檔。需要手動安裝時，將同一 Release 的 Windows-x64.zip 解到同層 Game 資料夾，保留 version.json、最後的文明.exe、最後的文明_Data、UnityPlayer.dll 和其他所有檔案。不要使用 GitHub 的 Source code 壓縮檔。

連上相容的正式發布時，首次安裝會自動下載、驗證、安裝並啟動。已有遊戲且無新版時直接啟動。有新版時先顯示「更新」，按下後才會下載套件、驗證、安裝並啟動新版。等待期間可以關閉啟動器。

首次正式發布前，請使用完整的本機驗收資料夾。看到「尚無相容的正式版本」後按「啟動本機版」。只有啟動器而沒有 Game 時，需要等到有相容 Release 或完成手動安裝。檢查或下載失敗可按重試。遊戲執行中請先正常離開。更新期間保留網路及至少 5 GiB 額外空間。Game 和 .previous 僅供本程式管理，請勿存放私人檔案。保留上一版以便復原。若本機已毀損、手動修改或有異常檔案，先保存原件，再以全新資料夾完整安裝。

啟動器只更新遊戲。更換啟動器時需經官方 Release 另行下載。Windows 存檔位在 %USERPROFILE%\AppData\LocalLow\DefaultCompany\My project，PlayerPrefs 在 HKCU\Software\DefaultCompany\My project。正式 Player 正常遊玩會自動存檔。驗收請使用獨立 Windows 測試帳戶或指定隔離版。

## 維護者

City.ico 的指定來源為 768 × 768 RGBA 的 City_Transparent.png。可用 `./Distribution/NewCityIcon.ps1 -Source <原圖路徑> -Output <新的.ico路徑>` 重建六種尺寸。工具先比對原圖 SHA-256。核對輸出符合 Compile.ps1 固定的雜湊後，才使用同一份 ICO 建置 Launcher 及嵌入 Player。保留原圖及 Factory.png。

使用 PowerShell 7、Git LFS、Windows x64、.NET Framework 4.8 及其 csc、已授權的 Unity 2023.1.22f1 與 Windows Mono Build Support。確定已核准的完整 SHA、乾淨的遊戲來源和足夠容量。下例從專案根執行，work 須為新路徑。建置工具只將受追蹤的遊戲內容複製至隔離目錄，沿用 SDGOneClickWindowsBuild 的正式選關順序。

```powershell
$work = Join-Path $env:LOCALAPPDATA ("TLC-QA-" + [guid]::NewGuid().ToString('N'))
$sha = git rev-parse HEAD
$version = ./Distribution/Release.ps1 -Commit $sha
./Distribution/BuildPlayer.ps1 -ProjectCopy "$work/src" -Commit $sha
./Distribution/Package.ps1 -ProjectCopy "$work/src" -OutputRoot "$work/out" -Tools "$work/tools" -Version $version -Commit $sha
./Distribution/Compile.ps1 -Tools "$work/qa" -Install "$work/qa/app" -Tests
& "$work/qa/Tests.exe" "$work/fixture" "$work/results" "$work/out/Release"
if ($LASTEXITCODE) { throw 'Tests failed' }
./Distribution/TestRelease.ps1 -Assets "$work/out/Release"
./Distribution/Release.ps1 -Commit $sha -Assets "$work/out/Release"
```

Release.ps1 預設只讀遠端並核對版本、來源及檔案。Tests.exe 用獨立的模擬 Release 和實際 ZIP 驗證，僅在本次專用的 CodexSandboxOffline 測試帳戶啟動批次 Player。其他環境檢查啟動路徑，必須另外在隔離帳戶實測 Player。TestRelease.ps1 以記憶體內的 API 模擬發布，不對 GitHub 寫入。

## 正式啟用前

1. 先驗收、審查及另行取得 Git、整合、Runner、發布與啟用授權。若整合後 main SHA 改變，必須以新的 main 重建，不可將舊 ZIP 改標為新來源。
2. Workflow 僅接受 main。它要求事先核准、隔離、一次性的 Windows x64 Runner，標籤 tlc-unity-2023-1-22f1，具備以上工具及至少 30 GiB 建置餘裕。公開專案不能讓不受信任的 PR 執行在此建置機。平台無法強制限制時請維持停用。不要使用個人開發機作公開 Runner。授權由受管理的建置環境提供，不放入程式或套件。
3. 審查分支保護、Actions 權限、LFS 配額、素材發布權利和簽章需求。只有獲准後才設定 repository variable TLC_RELEASE_ENABLED 為 true。首次正式版為 v1.0.0，其後按正式三段式版本最大值自動增加修訂號。啟用後 main push 或選 main 手動觸發。建置工作只讀，發布工作在獨立 Windows 託管 Runner 執行，僅使用該工作短效 contents: write 權限。
4. 流程依觸發 SHA 建置並逐一核對草稿四項資產，發布前重查 main、版本及 Tag。若中文檔名被改寫、digest 不一致、版本已用、權限不足或 main 改變，先停下檢查，保留草稿並由維護者另行處理。禁止覆蓋舊 Release。上傳後核對 latest、Tag 和 SHA，使用全新安裝與舊版再測實際 GitHub 下載及自動更新。
5. HTTPS 和 SHA-256 的信任來源為此公開庫與 GitHub，沒有獨立發行人簽章。這套流程不涵蓋帳號遭接管、移除舊草稿或跨機斷電後的任意檔案損壞。GitHub 服務、速率限制或防護軟體阻擋時，保留紀錄，不關閉系統保護。
