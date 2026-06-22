# AudioAffinityService

`audiodg.exe`（および任意のプロセス）を固定 CPU コアにピン留めし、プロセス優先度を設定し続ける常駐 Windows サービス。
Process Lasso の「audiodg ルール」相当を自前で実装したもの。低レイテンシのオーディオ用途で、`audiodg` が他のワークロードと同じコアに乗ってジッタを生むのを防ぐのが主目的。

サービスは既定で **LocalSystem** として動くため、管理者昇格や `SeDebugPrivilege` の付与が自動的に満たされ、`audiodg.exe`（LOCAL SERVICE で動くシステムプロセス）にも affinity / priority を適用できる。

## 仕組み

2 系統で適用する:

1. **定期リコンサイル**（既定 3 秒ごと）― 対象プロセスを総ざらいして、affinity / priority がずれていたら直す。何かに上書きされても自己修復する安全網。
2. **プロセス生成ウォッチャ**（WMI）― `audiodg` がデバイス構成変更などで再起動した瞬間に即適用する高速パス。

値が既に正しいときは set しない（無駄な syscall とログを避ける）。

## 必要なもの

- .NET 10 SDK（ビルド用）… `dotnet --version` が `10.x` なら OK
- Windows x64
- 管理者権限（インストール時のみ）

## ビルド（単一 exe）

プロジェクトフォルダで:

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

`publish\AudioAffinityService.exe` と `publish\appsettings.json` が出力される。
`appsettings.json` は exe の隣に残るので、ビルドし直さずに設定を変更できる。

> .NET ランタイムを別途入れている場合は `--self-contained false` でも可（exe が小さくなる）。

## 設定（appsettings.json）

```json
"Affinity": {
  "ReconcileIntervalSeconds": 3,
  "UseProcessWatcher": true,
  "Targets": [
    { "ProcessName": "audiodg", "Cores": [ 0 ], "Priority": "High" }
  ]
}
```

| キー | 意味 |
| --- | --- |
| `ReconcileIntervalSeconds` | 定期スキャン間隔（秒）。最小 1 |
| `UseProcessWatcher` | `true` なら WMI でプロセス生成イベントも監視する |
| `Targets[].ProcessName` | `.exe` を付けないプロセス名（例: `audiodg`） |
| `Targets[].Cores` | 論理プロセッサ番号の配列。`[0]` で CPU0 のみ、`[2,3]` なら 2 コアに展開 |
| `Targets[].Priority` | `Idle` / `BelowNormal` / `Normal` / `AboveNormal` / `High` / `RealTime` |

### 複数プロセスを管理する

`Targets` に行を足すだけ。プロセス名は `.exe` 抜きで指定する:

```json
"Targets": [
  { "ProcessName": "audiodg", "Cores": [ 0 ],    "Priority": "High" },
  { "ProcessName": "MyApp",   "Cores": [ 2, 3 ], "Priority": "AboveNormal" }
]
```

実際のプロセス名がわからないときは以下で確認できる:

```powershell
Get-Process | Where-Object { $_.ProcessName -like '*MyApp*' } |
    Select-Object ProcessName, Id, Path
```

## テスト（インストール前に動作確認）

管理者 PowerShell で exe を直接起動すると、サービスではなくコンソールアプリとして動き、ログがその場に流れる:

```powershell
cd publish
.\AudioAffinityService.exe
```

`audiodg (pid ...) affinity -> 0x1` のような行が出れば適用成功。`Ctrl+C` で停止。

## インストール / アンインストール

管理者 PowerShell で実行する:

```powershell
.\Install.ps1     # サービス登録＋自動起動＋開始
.\Uninstall.ps1   # 停止＋削除
```

`Install.ps1` は `start= auto` でサービスを登録するので、**OS 再起動後も自動で立ち上がる**。クラッシュ時も 5 秒間隔で最大 3 回まで自動再起動するよう設定される。

### 「スクリプトが実行できない」と言われたら

実行ポリシーで弾かれている場合は、以下のいずれかで対処する:

```powershell
# その場で 1 回だけバイパス（おすすめ）
powershell -ExecutionPolicy Bypass -File .\Install.ps1

# または現在のユーザーで恒久的に許可
Set-ExecutionPolicy -Scope CurrentUser RemoteSigned
```

### 設定変更の反映

`appsettings.json` を編集したらサービス再起動で反映される:

```powershell
Restart-Service AudioAffinityService
```

## ログの確認

サービスとして動作中のログは **イベントビューア → Windows ログ → Application**、ソース `AudioAffinityService` に出る。

## トラブルシュート

- **`affinity set failed: Access is denied`**
  環境によっては `audiodg` が保護プロセス（PPL）扱いで、LocalSystem でも affinity 変更が弾かれる。この場合は priority だけ通ることもあるので、コンソール実行で `priority -> High` の行が出るか確認するとよい。
- **ウォッチャが動かない**
  WMI が無効・制限されていてもサービスは落ちず、定期リコンサイルだけで適用し続ける。即時反応が要らなければ `"UseProcessWatcher": false` でもよい。
- **`RealTime` について**
  `RealTime` は強力だが、やりすぎると audio ドライバ自体を含む他処理を逆に飢えさせて悪化することがある。まずは `High` を推奨。

## ライセンス

MIT
