# Security Policy / セキュリティポリシー

[日本語](#日本語) | [English](#english)

---

## 日本語

### サポート対象バージョン

現在、セキュリティアップデートの提供対象となるバージョンは以下の通りです。

| バージョン | サポート状況 |
| :--- | :--- |
| `1.8.x`（最新安定版） | :white_check_mark: サポート対象 |
| `1.7.x` | :white_check_mark: 保守対象（セキュリティ修正のみバックポート） |
| `1.6.x` | :x: サポート終了（`1.8.x` への移行を推奨） |
| `1.5.x` | :x: サポート終了 |
| `1.4.x` | :x: サポート終了 |
| `1.3.x` | :x: サポート終了 |
| `1.2.x` | :x: サポート終了 |
| `1.1.x` | :x: サポート終了 |
| `1.0.x` | :x: サポート終了 |
| `< 1.0.0`（Beta / RC） | :x: サポート終了 |

### 脆弱性の報告方法

JinraiFTPD のセキュリティ上の脆弱性を発見された場合は、**公開の GitHub Issue や Pull Request には投稿せず**、以下の手順で非公開にてご報告ください。

1. 本リポジトリの **Security and quality** タブを開きます。
2. ページ右上の **Report a vulnerability** ボタンを選択し、必要事項を入力して送信してください。

#### 報告に含めていただきたい情報
- 対象バージョンおよび実行環境（OS / アーキテクチャ / 配布形態）
- 該当コンポーネント（例：Rust FTP/FTPS エンジン、VFS / ACL、管理 Web UI / API、IPC 境界、インストーラー等）
- 問題の再現手順・PoC（概念実証コードや設定例）
- 想定される影響範囲（権限昇格、パストラバーサル、認証バイパス、DoS 等）

### 対応方針と目安

- 個人開発かつ AI ツールを活用した開発体制のため、原則として **3〜5 営業日以内** に受領確認を行いますが、利用している AI サービスの利用上限（クォータ）に達した場合や開発者の都合により、制限回復・調査・修正パッチの作成までに通常より時間を要する場合があります。あらかじめご了承ください。
- 修正パッチおよびリリース準備が整うまで、脆弱性の詳細を第三者へ公開しないよう（Coordinated Vulnerability Disclosure）ご協力をお願いいたします。

---

## English

### Supported Versions

The following versions of JinraiFTPD are currently receiving security updates:

| Version | Supported |
| :--- | :--- |
| `1.8.x` (Latest Stable) | :white_check_mark: Supported |
| `1.7.x` | :white_check_mark: Maintenance (security fixes backported) |
| `1.6.x` | :x: Not supported (please upgrade to `1.8.x`) |
| `1.5.x` | :x: Not supported |
| `1.4.x` | :x: Not supported |
| `1.3.x` | :x: Not supported |
| `1.2.x` | :x: Not supported |
| `1.1.x` | :x: Not supported |
| `1.0.x` | :x: Not supported |
| `< 1.0.0` (Beta / RC) | :x: Not supported |

### Reporting a Vulnerability

If you discover a security vulnerability in JinraiFTPD, **please do NOT open a public GitHub Issue or Pull Request**. Instead, report it privately via GitHub Security Advisories:

1. Open the **Security and quality** tab in this repository.
2. Click the **Report a vulnerability** button in the upper-right corner, fill in the required details, and submit the report.

#### What to Include
- Affected version and environment (OS, architecture, distribution package)
- Affected component (e.g., Rust FTP/FTPS engine, VFS/ACL, Management Web UI/API, IPC boundary, installer)
- Steps to reproduce or a Proof of Concept (PoC)
- Potential impact (e.g., privilege escalation, path traversal, authentication bypass, DoS)

### Response & Disclosure Policy

- Because this project is independently maintained with the assistance of AI development tools, responses are handled on a best-effort basis. While we aim to provide an initial acknowledgment within **3–5 business days**, investigation, remediation, and patch development may take longer than usual if AI service usage quotas are reached or due to maintainer availability. Thank you for your understanding.
- We kindly ask that you follow Coordinated Vulnerability Disclosure and refrain from publicly disclosing details until a fix has been released.
