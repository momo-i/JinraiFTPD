# Security Policy / セキュリティポリシー

[日本語](#日本語) | [English](#english)

---

## 日本語

### サポート対象バージョン

現在、セキュリティアップデートの提供対象となるバージョンは以下の通りです。

| バージョン | サポート状況 |
| :--- | :--- |
| `0.2.x` (Beta) | :white_check_mark: サポート対象 |
| `< 0.2.0` | :x: サポート終了 |

### 脆弱性の報告方法

JinraiFTPD のセキュリティ上の脆弱性を発見された場合は、**公開の GitHub Issue や Pull Request には投稿せず**、以下の手順で非公開にてご報告ください。

1. 本リポジトリの **Security** タブを開きます。
2. **Advisories** → **Report a vulnerability**（脆弱性を報告）を選択し、必要事項を入力して送信してください。

#### 報告に含めていただきたい情報
- 対象バージョンおよび実行環境（OS / アーキテクチャ / 配布形態）
- 該当コンポーネント（例：Rust FTP/FTPS エンジン、VFS / ACL、管理 Web UI / API、IPC 境界、インストーラー等）
- 問題の再現手順・PoC（概念実証コードや設定例）
- 想定される影響範囲（権限昇格、パストラバーサル、認証バイパス、DoS 等）

### 対応方針と目安

- 個人開発プロジェクトのためベストエフォートでの対応となりますが、原則として **3〜5 営業日以内** に受領確認を行います。
- 修正パッチおよびリリース準備が整うまで、脆弱性の詳細を第三者へ公開しないよう（Coordinated Vulnerability Disclosure）ご協力をお願いいたします。

---

## English

### Supported Versions

The following versions of JinraiFTPD are currently receiving security updates:

| Version | Supported |
| :--- | :--- |
| `0.2.x` (Beta) | :white_check_mark: Supported |
| `< 0.2.0` | :x: Not supported |

### Reporting a Vulnerability

If you discover a security vulnerability in JinraiFTPD, **please do NOT open a public GitHub Issue or Pull Request**. Instead, report it privately via GitHub Security Advisories:

1. Navigate to the **Security** tab of this repository.
2. Click **Advisories** → **Report a vulnerability**, and submit the details privately.

#### What to Include
- Affected version and environment (OS, architecture, distribution package)
- Affected component (e.g., Rust FTP/FTPS engine, VFS/ACL, Management Web UI/API, IPC boundary, installer)
- Steps to reproduce or a Proof of Concept (PoC)
- Potential impact (e.g., privilege escalation, path traversal, authentication bypass, DoS)

### Response & Disclosure Policy

- As this is an independently maintained project, responses are handled on a best-effort basis, with an initial acknowledgment typically within **3–5 business days**.
- We kindly ask that you follow Coordinated Vulnerability Disclosure and refrain from publicly disclosing details until a fix has been released.
