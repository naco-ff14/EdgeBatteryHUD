# Edge Battery HUD

DualSense Edge のバッテリー残量を FF14 の Dalamud 情報バーまたは画面端に表示する、Windows 用の非公式 Dalamud プラグインです。AltMate は不要です。

## 導入

1. FF14 で `/xlsettings` → **試験的機能 (Experimental)** → **カスタムプラグインリポジトリ** を開きます。
2. 次の URL を追加して保存します。

   ```text
   https://raw.githubusercontent.com/naco-ff14/EdgeBatteryHUD/main/repo.json
   ```

3. `/xlplugins` で **Edge Battery HUD** を検索してインストールします。試作 DLL を「開発プラグインの場所」に登録済みなら、その登録だけ先に外してください。
4. `/edgebattery` で表示先を調整できます。情報バーの「Edge Battery HUD」をクリックしても設定を開けます。`/edgebattery toggle` で表示を切り替えます。

## 対応・制限

- Windows x64、Dalamud API 15、Sony DualSense Edge（PID 0DF2）。
- 初期設定では Dalamud のサーバー情報バーに表示し、残量が 20% 以下で赤になります。従来のオーバーレイは表示先から選べます。前面の FF14 にのみ表示する設定は解除できます。
- 本体から届いた情報を読むだけです。Bluetooth の通信内容に残量がない場合は `Edge --` と出ます。入力を優先し、レポートモードやコントローラーのプロファイルは変更しません。表示値は機器が報告する段階に基づく目安です。
- 自動テストと API 15 の参照 DLL に対するビルドは確認済みです。ゲーム内での表示と Bluetooth 実機は未確認です。

## ビルド

Windows x64 で .NET 10 SDK と Dalamud API 15 の DLL が必要です。使用する Dalamud のフォルダーがプロジェクトの既定と異なる場合は `-DalamudRef` で指定できます。

```powershell
.\scripts\Build-Release.ps1
# 別の参照ディレクトリを使う場合
.\scripts\Build-Release.ps1 -DalamudRef 'C:\path\to\Dalamud'
```

`release/latest.zip` に DLL とマニフェストを配置します。自動テストは `dotnet run --project .\Probe` でも実行できます。