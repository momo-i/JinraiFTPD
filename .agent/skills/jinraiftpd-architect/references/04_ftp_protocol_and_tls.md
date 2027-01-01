# 04. FTP / FTPS プロトコル・状態遷移・TLS再利用仕様

## 1. セキュリティ既定値
- 平文 FTP・`CCC`・`FXP`：初期無効（平文FTPのみ管理画面から警告付き有効化可）。
- Explicit FTPS（Port 21, `AUTH TLS`）：初期有効。Implicit FTPS（Port 990）：設定有効化可。
- TLSバージョン：TLS 1.2 / 1.3 のみ。データ接続暗号化 `PROT P` 必須。
- **データ接続 TLS セッション再利用（Session Resumption）必須**：制御リスナーとデータリスナーで同一の `Arc<rustls::ServerConfig>` を共有し、`ServerSessionMemoryCache::new(4096)` を設定して制御・データ間の TLS セッション再利用を成立させること（FileZilla / WinSCP 互換性要件）。
- `PASV` / `EPSV` 受け入れ時はデータソケットの接続元IPが制御接続クライアントIPと一致することを検証する。`PORT` / `EPRT` も同様にクライアントIP一致を検証し FTP Bounce を防ぐ。

## 2. 必須対応 FTP コマンド
`USER`, `PASS`, `AUTH` (`TLS`), `PBSZ`, `PROT` (`P`), `REIN`, `QUIT`, `FEAT`, `OPTS` (`UTF8 ON`), `SYST`, `NOOP`, `HELP`, `STAT`, `PWD`, `XPWD`, `CWD`, `XCWD`, `CDUP`, `XCUP`, `MKD`, `XMKD`, `RMD`, `XRMD`, `LIST`, `NLST`, `MLSD`, `MLST`, `SIZE`, `MDTM`, `RETR`, `STOR`, `APPE`, `STOU`, `REST`, `ABOR`, `ALLO`, `DELE`, `RNFR`, `RNTO`, `PASV`, `EPSV`, `PORT`, `EPRT`, `TYPE` (`A`/`I`), `MODE` (`S`), `STRU` (`F`)。

## 3. セッション状態遷移マトリクス
状態：`S0:Connected` → (`S1:TlsNegotiating`) → `S2:Unauthenticated` → `S3:Authenticated` → `S4:DataChannelReady` → `S5:Transferring` → `S6:Closing`
- コマンド行上限：`4,096` バイト。
- `PASS` は直前が `USER` の場合のみ受付。`RNTO` は直前が `RNFR` の場合のみ受付（違反時は `503`）。
- `REST <bytes>` は `pending_rest_offset` を保持し、直後の転送コマンドで消費、他のコマンドでクリア。
- `ABOR` は転送中の `CancellationToken` を発火し、C# 側へ `CancelTransfer` / `AbortWrite` を送信する。

## 4. OS 暗号機能制約および証明書既定値に関する補足
- Windows Server 2019 等の一部 OS 環境では、OS 側暗号機能の制約により特定プロトコル／暗号スイート（TLS 1.3 等）の挙動が制限される場合があるため、運用ドキュメントおよび実機検証で留意する。
- 管理画面（`SCR-041`）における新規証明書取得（ACME）および手動インポートの「用途」初期選択値は **`Both`（FTPS & 管理画面 両方）** とする（既存 API の `usage` 値契約は後方互換を維持）。
