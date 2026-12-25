# デバイス・ドライバー管理

Windows 11 Pro x64 向けのデスクトップアプリ。過去に接続した機器を、現在の接続状態、同じドライバーを参照する機器、使用目的と一緒に表示する。不具合の調査と、使わなくなった機器の整理を別の手順で進め、再接続できなくなる事故を防ぐ。

実装は仕様書「デバイス・ドライバー管理 実装仕様書 1.0」に従う。

## できること

- **機器台帳 (D01)**: 接続中 / 未接続 / 状態不明、機種、初回・最終観測、用途、保護状態
- **問題 (D02)**: Windows の問題コード、構成変更、SetupAPI のインストール記録を時系列表示
- **整理候補 (D03)**: 長期未接続の根拠、観測不足、保護、同じパッケージを使う機器
- **容量の確認 (D04)**: パッケージごとの参考容量、共有分、処理前後の空き容量差
- **整理・復旧 (D05)**: 登録解除とパッケージ削除を個別承認。退避、再検出、復旧を記録

自動削除、ドライバーの一括更新、レジストリの直接修正は行わない。ネットワーク上の他の PC にはアクセスしない。

## 対象環境

- 仕様上の対象: **Windows 11 Pro x64** のサポート期間内ビルド
- インストーラー: Windows 11 x64（ビルド 22000 以降）。Pro 以外では起動時に対象外の可能性を表示する
- 容量調査の `pnputil /enum-drivers /files` は **Windows 11 22H2 以降**
- 配布物は自己完結型のため、実行先に .NET SDK は不要

初回配布は読み取り機能が中心。変更機能は機器クラスごとの復旧試験を通過するまで無効（読み取り専用）。一覧形式を解釈できない場合も読み取り専用へ戻す。

## ビルドとインストーラー

.NET 10 SDK が必要。インストーラー生成には NSIS (`makensis`) を使う。

Windows:

```powershell
powershell -ExecutionPolicy Bypass -File .\packaging\build-installer.ps1
```

Linux:

```bash
./packaging/build-installer.sh
```

生成物: `dist/WinDevManage-Setup-x64.exe`

Windows での開き方、実行、発行、既知の制限は `docs/windows-work-procedure.md` を見る。実装した範囲は `docs/system-specification.md` を見る。開発用署名は公開されたコード署名ではない。Visual Studio では `WinDevManage.sln` を開く。

## データ位置

- 利用者台帳: `%LOCALAPPDATA%\WinDevManage\ledger.db`（識別情報は DPAPI）
- 共通の保護台帳: `%ProgramData%\WinDevManage\shared.db`
- 退避: `%LOCALAPPDATA%\WinDevManage\backups`

CSV 書き出しではシリアル番号と個人パスを既定で伏せる。

## 試験

```bash
dotnet test tests/WinDevManage.Tests/WinDevManage.Tests.csproj
```

T01–T07 は架空の機器一覧で判定する。登録解除と復旧の実機試験は、復元できる検証用 Windows と専用周辺機器で行う。
