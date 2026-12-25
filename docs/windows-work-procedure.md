# Windows での作業手順

この文書は、配布 zip を Windows 実機へコピーしたあと、プロジェクトを開いて続きの作業をするための手順である。Linux のビルド環境は使わない。

対象読者: このアプリの所有者  
作成日: 2026年12月25日

## 1. 用意するもの

必須:

- Windows 11 x64（ビルド 22000 以降）。仕様上の対象は Windows 11 Pro
- 管理者としてログオンできること。詳細調査とインストーラー実行で UAC が出る

ビルドと試験をする場合:

- .NET 10 SDK（x64）
- Visual Studio 2022 以降。ワークロード「.NET デスクトップ開発」を入れる。ソリューションは `WinDevManage.sln` を開く
- NuGet 復元のためのインターネット接続

インストーラーを作り直す場合:

- NSIS 3（`makensis.exe` が PATH にあること）

任意:

- Git。zip にはソース一式が入っているので、続きの作業だけなら必須ではない

この zip の `app` フォルダーと、同じ media フォルダーのセットアップは自己完結型なので、動かして画面を見るだけなら SDK は不要。

## 2. zip の中身

展開後の構成:

```
WinDevManage-Windows/
  README-FIRST.txt
  installer-README.txt    セットアップ本体の置き場所
  source/                 ソースとプロジェクト
  app/                    発行済みアプリ（自己完結）
  spec/                   原文の実装仕様書
  docs/                   システム仕様と本手順
```

セットアップ本体 `WinDevManage-Setup-x64.exe` は、この zip と同じ media フォルダーに別ファイルとして置いてある。zip と一緒にコピーする。

`source/` には `bin/`、`obj/`、開発用の秘密鍵は入れていない。復元は Windows 上で行う。

## 3. 展開

1. `WinDevManage-Windows.zip` を Windows PC にコピーする
2. 右クリックして「すべて展開」する。展開先は日本語や空白を含まないパスが扱いやすい。例: `C:\work\WinDevManage-Windows`
3. 展開後、`README-FIRST.txt` と `docs\windows-work-procedure.md` を開く

Windows がダウンロード由来としてブロックすることがある。その場合は zip のプロパティで「許可する」をオンにしてから展開する。

## 4. ツールなしでアプリを起動する

1. `app\WinDevManage.exe` を実行する
2. SmartScreen や「Windows によって PC が保護されました」と出たら、発行元が開発用の自己署名であるため。内容を確認したうえで実行する
3. 初回は機器台帳の走査が始まる。台帳は通常権限で表示する
4. パッケージ情報や容量を見るときは「詳細調査（昇格）」または「容量の確認」を選び、UAC を承認する
5. 変更操作（登録解除、退避、削除、再登録）は、初期状態では読み取り専用のため拒否される。これは仕様どおりの初回配布状態

発行済みフォルダーを別の場所へ移すときは、`app` フォルダーごと移す。`WinDevManage.exe` と `WinDevManage.Helper.exe` とランタイム DLL が同じフォルダーに必要。

同じ内容をセットアップから入れる場合:

1. zip と同じ場所にある `WinDevManage-Setup-x64.exe` を管理者として実行する
2. インストール先の既定は `C:\Program Files\WinDevManage`
3. スタートメニューまたはデスクトップの「デバイス・ドライバー管理」から起動する

インストーラーも開発用署名なので、SmartScreen の確認が出ることがある。Windows 11 x64 以外、またはビルド 22000 未満ではインストールを中止する。

## 5. プロジェクトを開く

1. .NET 10 SDK が入っていることを確認する

```bat
dotnet --list-sdks
```

`10.0` で始まる SDK が表示されればよい。

2. Visual Studio で `source\WinDevManage.sln` を開く
3. ソリューションの復元が終わるまで待つ。初回は NuGet パッケージを取得する
4. スタートアップ プロジェクトを `WinDevManage.App` にする
5. 構成は Debug または Release、プラットフォームは Any CPU のままでよい。発行時だけ `win-x64` を指定する

コマンドだけで進める場合:

```bat
cd /d C:\work\WinDevManage-Windows\source
dotnet restore WinDevManage.sln
dotnet build WinDevManage.sln -c Debug
```

Visual Studio が `.slnx` も開ける場合は `WinDevManage.slnx` でも同じプロジェクトが開く。互換性のため、通常は `.sln` を使う。

## 6. 実行と試験

画面をデバッグ実行する:

- Visual Studio で F5
- または

```bat
dotnet run --project src\WinDevManage.App\WinDevManage.App.csproj
```

このときヘルパー `WinDevManage.Helper.exe` が出力フォルダーに無いと、詳細調査や容量確認は失敗する。発行手順でアプリとヘルパーを同じフォルダーへ揃える。

単体試験:

```bat
dotnet test tests\WinDevManage.Tests\WinDevManage.Tests.csproj
```

この試験は架空の機器一覧を使う。T01–T07 の判定ロジックを確認する。実機の抜き差しやドライバー削除は行わない。

## 7. 発行とインストーラー作成

PowerShell で、リポジトリ相当の `source` フォルダーから実行する。

```powershell
cd C:\work\WinDevManage-Windows\source
powershell -ExecutionPolicy Bypass -File .\packaging\build-installer.ps1
```

このスクリプトは次を順に行う。

1. 単体試験
2. アプリを `win-x64` 自己完結で `dist\publish` へ発行
3. ヘルパーを発行し、`WinDevManage.Helper.exe` を同じ `dist\publish` へコピー
4. NSIS がある場合は `dist\WinDevManage-Setup-x64.exe` を作成

NSIS が無い場合、発行までは進む。そのときは `dist\publish\WinDevManage.exe` を直接起動できる。

手動で発行する場合:

```bat
dotnet publish src\WinDevManage.App\WinDevManage.App.csproj -c Release -r win-x64 --self-contained true -o dist\publish
dotnet publish src\WinDevManage.Helper\WinDevManage.Helper.csproj -c Release -r win-x64 --self-contained true -o dist\helper-publish
copy /Y dist\helper-publish\WinDevManage.Helper.exe dist\publish\
makensis packaging\windevmanage.nsi
```

Linux 用の `packaging/build-installer.sh` は Windows では使わない。

## 8. 実機で確認すること

まだ Windows 実機では確認していない。復元できる検証用 PC で、次を見る。

1. インストーラーまたは `app\WinDevManage.exe` が起動する
2. 機器台帳に接続中 / 未接続が出る。複合機器は機能数でまとまる
3. 「詳細調査（昇格）」でパッケージ情報が取れる。UAC を拒否すると調査未完了になる
4. 問題タブで、取得失敗が正常表示にならない
5. 初期状態では登録解除やパッケージ削除が読み取り専用で止まる
6. CSV にシリアル番号がそのまま出ない
7. 容量確認が 22H2 以降で参考値を出す。登録解除だけでは空き容量が増えたと出ない

破壊的な操作（登録解除、退避、削除、再登録）は、復元できる検証用 Windows と専用周辺機器だけで行う。研究・授業で使っている機器では行わない。

変更機能を試す前に、対象クラスの復旧試験を通す必要がある。現在の画面には、許可クラスを切り替える操作がない。共通台帳 `%ProgramData%\WinDevManage\shared.db` の `ReleasePolicy` を更新する手段を、実機確認のあとで足すか、検証用に直接更新する。初期値のままでは削除操作は成功しない。

## 9. データの場所

- 利用者台帳: `%LOCALAPPDATA%\WinDevManage\ledger.db`
- 共通の保護台帳: `%ProgramData%\WinDevManage\shared.db`
- 退避: `%LOCALAPPDATA%\WinDevManage\backups`

アンインストールしても、利用者データと退避ファイルは残す。退避の削除は利用者が確認して行う。

## 10. 既知の制限と、追加作業が必要なこと

- 署名は開発用の自己署名。公開配布では、信頼されたコード署名証明書でアプリ、ヘルパー、セットアップを署名し直す
- 対象は Windows 11 x64。仕様の対象エディションは Pro。Home などでも起動し得る
- 容量の `/enum-drivers /files` は Windows 11 22H2 以降
- 初回配布は読み取り専用。復旧試験前に変更機能を常用しない
- 許可クラスを画面から有効にする操作は未実装
- 拡張 INF とフィルタードライバーの削除は初版対象外
- 実機での画面操作、登録解除、復旧、性能目標（1,000 登録の一覧取得）は未確認
- この zip の発行物は Linux 上でクロスコンパイルしたもの。Windows で再発行して差し替えるのが安全
- 開発用証明書の秘密鍵は zip に含めていない。再署名する場合は、Windows 上で新しい証明書を用意する

## 11. 続きの作業の目安

1. 検証用 Windows 11 Pro x64 で起動と台帳表示を確認する
2. 詳細調査と容量確認を確認する
3. 読み取り専用で変更が止まることを確認する
4. 専用周辺機器で、クラスごとに復旧試験を行う
5. 試験に通ったクラスだけ変更機能を有効にする
6. 公開するなら、信頼された証明書で署名し直す
