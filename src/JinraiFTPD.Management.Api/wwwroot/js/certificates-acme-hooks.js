/**
 * @file certificates-acme-hooks.js
 * @description ACME 外部フックスクリプト生成ビルダー (PowerShell / Tera Term マクロ)・コピー/ダウンロード
 * @author momo-i
 * @created 2026-12-21
 * @updated 2026-12-26
 */

/**
 * [switchAcmeHookMode] 外部フックスクリプト設定のモード A（既存パス直接指定）とモード B（生成ビルダー）を切り替えます。
 * @param {'direct'|'builder'} mode - 切替先モード
 * @returns {void} なし
 */
function switchAcmeHookMode(mode) {
  const isBuilder = mode === 'builder';
  const hidden = document.getElementById('acme-hook-mode');
  if (hidden) hidden.value = isBuilder ? 'builder' : 'direct';
  document.getElementById('acme-hook-panel-direct')?.classList.toggle('hidden', isBuilder);
  document.getElementById('acme-hook-panel-builder')?.classList.toggle('hidden', !isBuilder);
  document.getElementById('acme-hook-mode-btn-direct')?.classList.toggle('active', !isBuilder);
  document.getElementById('acme-hook-mode-btn-builder')?.classList.toggle('active', isBuilder);
  if (isBuilder) {
    renderAcmeHookBuilder();
  }
}

/**
 * [escapePsSingleQuote] PowerShell 単一引用符文字列向けにアポストロフィを二重化します。
 * @param {string} val - 入力文字列
 * @returns {string} エスケープ済み文字列
 */
function escapePsSingleQuote(val) {
  return String(val ?? '').replace(/'/g, "''");
}

/**
 * [escapeTtlSingleQuote] Tera Term マクロ（TTL）のシングルクォート文字列内で単一引用符を安全にエスケープします。
 * @param {string} val - 対象文字列
 * @returns {string} エスケープ済み文字列
 */
function escapeTtlSingleQuote(val) {
  return String(val ?? '').replace(/'/g, "'#39'");
}

/**
 * [resolveHookTemplateChallengeType] 選択されたサンプルテンプレートに対応するチャレンジ種別を返します。
 * @param {string} tpl - テンプレート識別子
 * @returns {'dns-01'|'http-01'} チャレンジ種別
 */
function resolveHookTemplateChallengeType(tpl) {
  if (tpl === 'HttpRemoteTransfer' || tpl === 'TeraTermHttp01') return 'http-01';
  if (tpl === 'GenericCustom') return v('acme-hb-generic-ctype') === 'http-01' ? 'http-01' : 'dns-01';
  return 'dns-01';
}

/**
 * [buildTeraTermWrapperPs1] Tera Term マクロ（.ttl）を自動フォールバック探索付きの ttpmacro.exe で呼び出して終了待機する PowerShell ラッパーを生成します。
 * @param {string} macroExe - ユーザー指定の ttpmacro.exe パス
 * @param {string} ttlFileName - 呼び出す .ttl ファイル名
 * @param {string} phaseLabel - コメント表示用フェーズ名
 * @returns {string} PowerShell スクリプト本文
 */
function buildTeraTermWrapperPs1(macroExe, ttlFileName, phaseLabel) {
  return [
    `# JinraiFTPD ACME External Hook Wrapper - ${phaseLabel} (Tera Term)`,
    "$ErrorActionPreference = 'Stop'",
    '$TtpMacroCandidates = @(',
    `  '${escapePsSingleQuote(macroExe)}',`,
    "  'C:\\Program Files\\teraterm5\\ttpmacro.exe',",
    "  'C:\\Program Files (x86)\\teraterm5\\ttpmacro.exe',",
    "  'C:\\Program Files (x86)\\teraterm\\ttpmacro.exe'",
    ') | Select-Object -Unique',
    '$TtpMacro = $TtpMacroCandidates | Where-Object { -not [string]::IsNullOrWhiteSpace($_) -and (Test-Path -LiteralPath $_) } | Select-Object -First 1',
    'if (-not $TtpMacro) {',
    '  Write-Error "ttpmacro.exe not found. Searched paths: $($TtpMacroCandidates -join \', \')"',
    '  exit 1',
    '}',
    `$TtlPath  = Join-Path $PSScriptRoot '${escapePsSingleQuote(ttlFileName)}'`,
    'if (-not (Test-Path -LiteralPath $TtlPath)) { Write-Error "Tera Term macro file not found: $TtlPath"; exit 1 }',
    '$Domain = [string]$env:JINRAI_ACME_DOMAIN',
    '$Token  = [string]$env:JINRAI_ACME_TOKEN',
    '$Value  = [string]$env:JINRAI_ACME_VALUE',
    '$proc = Start-Process -FilePath $TtpMacro -ArgumentList @(\'/V\', "`"$TtlPath`"", "`"$Domain`"", "`"$Token`"", "`"$Value`"") -Wait -PassThru -NoNewWindow',
    'if ($proc.ExitCode -ne 0) {',
    '  throw "Tera Term macro ($TtlPath) failed with exit code $($proc.ExitCode)."',
    '}',
    ''
  ].join('\n');
}

/**
 * [buildTeraTermConnectLine] Tera Term マクロ用の SSH connect コマンド行（必要に応じて passwdfile / getpassword 含む）を生成します。
 * @returns {string} connect ブロック文字列
 */
function buildTeraTermConnectLine() {
  const host = v('acme-hb-tt-host').trim() || '192.168.1.20';
  const port = Math.max(1, Math.min(65535, Number(v('acme-hb-tt-port') || 22)));
  const user = v('acme-hb-tt-user').trim() || 'acme';
  const auth = v('acme-hb-tt-auth') || 'KeyFile';
  const passwdFile = v('acme-hb-tt-passfile').trim();
  if (auth === 'Password') {
    if (passwdFile) {
      return [
        `passwdfile = '${escapeTtlSingleQuote(passwdFile)}'`,
        `getpassword passwdfile 'jinraiftpd_ssh_pass' keypass`,
        `conn = '${escapeTtlSingleQuote(host)}:${port} /ssh /2 /auth=password /user=${escapeTtlSingleQuote(user)} /passwd='`,
        'strconcat conn \'"\'',
        'strconcat conn keypass',
        'strconcat conn \'"\'',
        'connect conn'
      ].join('\n');
    }
    return `connect '${escapeTtlSingleQuote(host)}:${port} /ssh /2 /auth=password /user=${escapeTtlSingleQuote(user)} /passwd=<REPLACE_WITH_PASSWORD>'`;
  }
  const keyFile = v('acme-hb-tt-keyfile').trim() || 'C:\\JinraiFTPD\\keys\\id_ed25519';
  if (passwdFile) {
    return [
      `passwdfile = '${escapeTtlSingleQuote(passwdFile)}'`,
      `getpassword passwdfile 'jinraiftpd_ssh_key' keypass`,
      `conn = '${escapeTtlSingleQuote(host)}:${port} /ssh /2 /auth=publickey /user=${escapeTtlSingleQuote(user)} /keyfile="${escapeTtlSingleQuote(keyFile)}" /passwd='`,
      'strconcat conn \'"\'',
      'strconcat conn keypass',
      'strconcat conn \'"\'',
      'connect conn'
    ].join('\n');
  }
  return `connect '${escapeTtlSingleQuote(host)}:${port} /ssh /2 /auth=publickey /user=${escapeTtlSingleQuote(user)} /keyfile="${escapeTtlSingleQuote(keyFile)}"'`;
}

/**
 * [buildTeraTermSecurityNotice] Tera Term 認証方式および passwdfile 指定有無に応じたセキュリティ注意文言を返します。
 * @param {string} auth - 認証方式 ('KeyFile' | 'Password')
 * @param {string} passwdFile - getpassword 用パスワードファイルパス
 * @returns {string} セキュリティ注意文言
 */
function buildTeraTermSecurityNotice(auth, passwdFile) {
  const hasPassFile = String(passwdFile ?? '').trim().length > 0;
  if (auth === 'Password') {
    return hasPassFile
      ? 'セキュリティ注意: SSH パスワードは Tera Term の getpassword により passwdfile へ暗号化保存して利用します。未作成の場合は初回のみ対話実行でパスワードを登録し、スクリプトおよびパスワードファイルの NTFS/ACL 権限をサービス実行アカウントのみに限定してください。公開鍵認証の利用を推奨します。'
      : 'セキュリティ警告: SSH パスワードは自動埋め込みせず <REPLACE_WITH_PASSWORD> として出力しています。スクリプトを配置先へ保存した後、管理者ご自身でプレースホルダーを実パスワードへ書き換え、配置フォルダ(.ttl/.ps1)の NTFS/ACL 権限をサービス実行アカウントのみに限定してください。公開鍵認証の利用を推奨します。';
  }
  if (hasPassFile) {
    return 'セキュリティ注意: 秘密鍵のパスフレーズは Tera Term の getpassword により passwdfile へ暗号化保存して利用します。未作成の場合は初回のみ対話実行でパスフレーズを登録し、秘密鍵・スクリプト・パスワードファイルの NTFS/ACL 権限をサービス実行アカウントのみに限定してください。';
  }
  return 'セキュリティ注意: スクリプトおよび秘密鍵・TSIG 鍵ファイルはサービス実行アカウントのみ読み取り可能なフォルダへ配置し、不要なアカウントからの参照を禁止してください。';
}

/**
 * [generateAcmeHookScripts] 現在選択中のテンプレートとパラメーターからサンプルスクリプト群を生成します。
 * @returns {{challengeType: string, files: Array<{fileName: string, description: string, content: string}>, securityNotice: string}} 生成結果
 */
function generateAcmeHookScripts() {
  const tpl = v('acme-hook-template') || 'WindowsDns';
  const challengeType = resolveHookTemplateChallengeType(tpl);
  let files = [];
  let securityNotice = 'セキュリティ注意: スクリプトおよび秘密鍵・TSIG 鍵ファイルはサービス実行アカウントのみ読み取り可能なフォルダへ配置し、不要なアカウントからの参照を禁止してください。';

  if (tpl === 'WindowsDns') {
    const dnsServer = v('acme-hb-dns-server').trim() || '192.168.1.10';
    const dnsZone = (v('acme-hb-dns-zone').trim() || 'example.com').replace(/\.+$/, '');
    const hdr = [
      "$ErrorActionPreference = 'Stop'",
      `$DnsServer = '${escapePsSingleQuote(dnsServer)}'`,
      `$DnsZone   = '${escapePsSingleQuote(dnsZone)}'`,
      '$Domain    = ($env:JINRAI_ACME_DOMAIN).Trim().TrimEnd(\'.\')',
      '$Value     = $env:JINRAI_ACME_VALUE',
      'if ([string]::IsNullOrWhiteSpace($Domain) -or [string]::IsNullOrWhiteSpace($Value)) {',
      "  throw 'JINRAI_ACME_DOMAIN / JINRAI_ACME_VALUE environment variables are not set.'",
      '}',
      "$RecordName = '_acme-challenge'",
      'if ($Domain.Length -gt $DnsZone.Length -and $Domain.EndsWith(".$DnsZone", [System.StringComparison]::OrdinalIgnoreCase)) {',
      '  $SubPart = $Domain.Substring(0, $Domain.Length - $DnsZone.Length - 1)',
      '  $RecordName = "_acme-challenge.$SubPart"',
      '}'
    ].join('\n');
    files = [
      {
        fileName: 'acme-create.ps1',
        description: 'Windows DNS TXT レコード作成スクリプト (PowerShell)',
        content: `# JinraiFTPD ACME External Hook (Create) - Windows DNS Server\n${hdr}\nAdd-DnsServerResourceRecord -Txt -Name $RecordName -ZoneName $DnsZone -DescriptiveText $Value -ComputerName $DnsServer -TimeToLive ([TimeSpan]::FromSeconds(60))\nWrite-Output "[JinraiFTPD] Added TXT $RecordName.$DnsZone on $DnsServer"\n`
      },
      {
        fileName: 'acme-cleanup.ps1',
        description: 'Windows DNS TXT レコード削除スクリプト (PowerShell)',
        content: `# JinraiFTPD ACME External Hook (Cleanup) - Windows DNS Server\n${hdr}\nRemove-DnsServerResourceRecord -ZoneName $DnsZone -RRType Txt -Name $RecordName -RecordData $Value -ComputerName $DnsServer -Force -ErrorAction SilentlyContinue\nWrite-Output "[JinraiFTPD] Removed TXT $RecordName.$DnsZone on $DnsServer"\n`
      }
    ];
  } else if (tpl === 'BindNsupdate') {
    const dnsServer = v('acme-hb-dns-server').trim() || '192.168.1.10';
    const dnsZone = (v('acme-hb-dns-zone').trim() || 'example.com').replace(/\.+$/, '');
    const tsigKey = v('acme-hb-tsig-key').trim() || 'C:\\JinraiFTPD\\keys\\acme-tsig.key';
    const nsupdateExe = v('acme-hb-nsupdate').trim() || 'C:\\Program Files\\ISC BIND 9\\bin\\nsupdate.exe';
    const common = [
      "$ErrorActionPreference = 'Stop'",
      `$DnsServer   = '${escapePsSingleQuote(dnsServer)}'`,
      `$DnsZone     = '${escapePsSingleQuote(dnsZone)}'`,
      `$TsigKeyPath = '${escapePsSingleQuote(tsigKey)}'`,
      `$NsupdateExe = '${escapePsSingleQuote(nsupdateExe)}'`,
      '$Domain      = ($env:JINRAI_ACME_DOMAIN).Trim().TrimEnd(\'.\')',
      '$Value       = $env:JINRAI_ACME_VALUE',
      '$RecordFqdn  = "_acme-challenge.$Domain."'
    ].join('\n');
    files = [
      {
        fileName: 'acme-create.ps1',
        description: 'BIND / nsupdate TXT レコード追加スクリプト (PowerShell)',
        content: `# JinraiFTPD ACME External Hook (Create) - BIND nsupdate\n${common}\n$commands = @"\nserver $DnsServer\nzone $DnsZone.\nupdate add $RecordFqdn 60 TXT "$Value"\nsend\n"@\n$commands | & $NsupdateExe -k $TsigKeyPath\nif ($LASTEXITCODE -ne 0) { throw "nsupdate failed with exit code $LASTEXITCODE" }\n`
      },
      {
        fileName: 'acme-cleanup.ps1',
        description: 'BIND / nsupdate TXT レコード削除スクリプト (PowerShell)',
        content: `# JinraiFTPD ACME External Hook (Cleanup) - BIND nsupdate\n${common}\n$commands = @"\nserver $DnsServer\nzone $DnsZone.\nupdate delete $RecordFqdn TXT "$Value"\nsend\n"@\n$commands | & $NsupdateExe -k $TsigKeyPath\nif ($LASTEXITCODE -ne 0) { throw "nsupdate cleanup failed with exit code $LASTEXITCODE" }\n`
      }
    ];
  } else if (tpl === 'HttpRemoteTransfer') {
    const method = v('acme-hb-http-method') || 'Smb';
    const remote = v('acme-hb-remote-webroot').trim() || (method === 'Scp' ? 'acme@192.168.1.20:/var/www/html' : '\\\\web-pc\\webroot');
    if (method === 'Smb') {
      files = [
        {
          fileName: 'acme-create.ps1',
          description: 'HTTP-01 SMB 共有フォルダ検証ファイル配置スクリプト (PowerShell)',
          content: `# JinraiFTPD ACME External Hook (Create) - HTTP-01 SMB Share\n$ErrorActionPreference = 'Stop'\n$Webroot = '${escapePsSingleQuote(remote)}'\n$Token   = $env:JINRAI_ACME_TOKEN\n$Value   = $env:JINRAI_ACME_VALUE\n$ChallengeDir = Join-Path $Webroot '.well-known\\acme-challenge'\nNew-Item -ItemType Directory -Path $ChallengeDir -Force | Out-Null\n$TargetFile = Join-Path $ChallengeDir $Token\n[System.IO.File]::WriteAllText($TargetFile, $Value, [System.Text.UTF8Encoding]::new($false))\n`
        },
        {
          fileName: 'acme-cleanup.ps1',
          description: 'HTTP-01 SMB 共有フォルダ検証ファイル削除スクリプト (PowerShell)',
          content: `# JinraiFTPD ACME External Hook (Cleanup) - HTTP-01 SMB Share\n$ErrorActionPreference = 'Stop'\n$Webroot = '${escapePsSingleQuote(remote)}'\n$Token   = $env:JINRAI_ACME_TOKEN\n$TargetFile = Join-Path (Join-Path $Webroot '.well-known\\acme-challenge') $Token\nif (Test-Path -LiteralPath $TargetFile) { Remove-Item -LiteralPath $TargetFile -Force }\n`
        }
      ];
    } else {
      const sshKey = v('acme-hb-scp-key').trim() || 'C:\\JinraiFTPD\\keys\\id_ed25519';
      const colonIdx = remote.indexOf(':');
      const scpHost = (colonIdx > 1 && colonIdx + 1 < remote.length) ? remote.slice(0, colonIdx) : 'acme@192.168.1.20';
      const scpPath = (colonIdx > 1 && colonIdx + 1 < remote.length) ? remote.slice(colonIdx + 1) : remote;
      files = [
        {
          fileName: 'acme-create.ps1',
          description: 'HTTP-01 scp ファイル転送スクリプト (PowerShell)',
          content: `# JinraiFTPD ACME External Hook (Create) - HTTP-01 SCP Transfer\n$ErrorActionPreference = 'Stop'\n$RemoteHost    = '${escapePsSingleQuote(scpHost)}'\n$RemoteWebroot = '${escapePsSingleQuote(scpPath)}'\n$SshKeyPath    = '${escapePsSingleQuote(sshKey)}'\n$Token = $env:JINRAI_ACME_TOKEN\n$Value = $env:JINRAI_ACME_VALUE\n$TempFile = [System.IO.Path]::GetTempFileName()\ntry {\n  [System.IO.File]::WriteAllText($TempFile, $Value, [System.Text.UTF8Encoding]::new($false))\n  & ssh -i $SshKeyPath -o StrictHostKeyChecking=accept-new $RemoteHost "mkdir -p '$RemoteWebroot/.well-known/acme-challenge'"\n  if ($LASTEXITCODE -ne 0) { throw "ssh mkdir failed ($LASTEXITCODE)" }\n  & scp -i $SshKeyPath -o StrictHostKeyChecking=accept-new $TempFile "\${RemoteHost}:\${RemoteWebroot}/.well-known/acme-challenge/\${Token}"\n  if ($LASTEXITCODE -ne 0) { throw "scp upload failed ($LASTEXITCODE)" }\n} finally {\n  if (Test-Path -LiteralPath $TempFile) { Remove-Item -LiteralPath $TempFile -Force }\n}\n`
        },
        {
          fileName: 'acme-cleanup.ps1',
          description: 'HTTP-01 SSH ファイル削除スクリプト (PowerShell)',
          content: `# JinraiFTPD ACME External Hook (Cleanup) - HTTP-01 SCP Cleanup\n$ErrorActionPreference = 'Stop'\n$RemoteHost    = '${escapePsSingleQuote(scpHost)}'\n$RemoteWebroot = '${escapePsSingleQuote(scpPath)}'\n$SshKeyPath    = '${escapePsSingleQuote(sshKey)}'\n$Token = $env:JINRAI_ACME_TOKEN\n& ssh -i $SshKeyPath -o StrictHostKeyChecking=accept-new $RemoteHost "rm -f '$RemoteWebroot/.well-known/acme-challenge/$Token'"\nif ($LASTEXITCODE -ne 0) { throw "ssh cleanup failed ($LASTEXITCODE)" }\n`
        }
      ];
    }
  } else if (tpl === 'TeraTermHttp01') {
    const macroExe = v('acme-hb-tt-exe').trim() || 'C:\\Program Files\\teraterm5\\ttpmacro.exe';
    const remoteWebroot = (v('acme-hb-tt-webroot').trim() || '/var/www/html').replace(/\/+$/, '') || '/';
    const conn = buildTeraTermConnectLine();
    files = [
      {
        fileName: 'acme-create.ps1',
        description: 'Tera Term マクロ呼び出しラッパー (Create / PowerShell)',
        content: buildTeraTermWrapperPs1(macroExe, 'acme-create.ttl', 'Create (HTTP-01)')
      },
      {
        fileName: 'acme-cleanup.ps1',
        description: 'Tera Term マクロ呼び出しラッパー (Cleanup / PowerShell)',
        content: buildTeraTermWrapperPs1(macroExe, 'acme-cleanup.ttl', 'Cleanup (HTTP-01)')
      },
      {
        fileName: 'acme-create.ttl',
        description: '別 Linux Web サーバー HTTP-01 配置用 Tera Term マクロ (.ttl)',
        content: [
          '; JinraiFTPD ACME HTTP-01 Create Macro (Tera Term)',
          '; 引数: param2=JINRAI_ACME_DOMAIN, param3=JINRAI_ACME_TOKEN, param4=JINRAI_ACME_VALUE',
          conn,
          "wait '$' '#'",
          `challenge_dir = '${escapeTtlSingleQuote(remoteWebroot)}/.well-known/acme-challenge'`,
          'sprintf2 cmd "mkdir -p \'%s\' && printf \'%%s\' \'%s\' > \'%s/%s\'" challenge_dir param4 challenge_dir param3',
          'sendln cmd',
          "wait '$' '#'",
          "sendln 'exit'",
          'closett',
          'end',
          ''
        ].join('\n')
      },
      {
        fileName: 'acme-cleanup.ttl',
        description: '別 Linux Web サーバー HTTP-01 削除用 Tera Term マクロ (.ttl)',
        content: [
          '; JinraiFTPD ACME HTTP-01 Cleanup Macro (Tera Term)',
          '; 引数: param2=JINRAI_ACME_DOMAIN, param3=JINRAI_ACME_TOKEN, param4=JINRAI_ACME_VALUE',
          conn,
          "wait '$' '#'",
          `challenge_dir = '${escapeTtlSingleQuote(remoteWebroot)}/.well-known/acme-challenge'`,
          'sprintf2 cmd "rm -f \'%s/%s\'" challenge_dir param3',
          'sendln cmd',
          "wait '$' '#'",
          "sendln 'exit'",
          'closett',
          'end',
          ''
        ].join('\n')
      }
    ];
    securityNotice = buildTeraTermSecurityNotice(v('acme-hb-tt-auth') || 'KeyFile', v('acme-hb-tt-passfile'));
  } else if (tpl === 'TeraTermDns01') {
    const macroExe = v('acme-hb-tt-exe').trim() || 'C:\\Program Files\\teraterm5\\ttpmacro.exe';
    const remoteTsig = v('acme-hb-tt-tsig').trim();
    const nsPrefix = remoteTsig ? `nsupdate -k '${escapeTtlSingleQuote(remoteTsig)}'` : 'nsupdate';
    const conn = buildTeraTermConnectLine();
    files = [
      {
        fileName: 'acme-create.ps1',
        description: 'Tera Term マクロ呼び出しラッパー (Create / PowerShell)',
        content: buildTeraTermWrapperPs1(macroExe, 'acme-create.ttl', 'Create (DNS-01)')
      },
      {
        fileName: 'acme-cleanup.ps1',
        description: 'Tera Term マクロ呼び出しラッパー (Cleanup / PowerShell)',
        content: buildTeraTermWrapperPs1(macroExe, 'acme-cleanup.ttl', 'Cleanup (DNS-01)')
      },
      {
        fileName: 'acme-create.ttl',
        description: '別 Linux DNS サーバー nsupdate 追加用 Tera Term マクロ (.ttl)',
        content: [
          '; JinraiFTPD ACME DNS-01 Create Macro (Tera Term + nsupdate)',
          '; 引数: param2=JINRAI_ACME_DOMAIN, param3=JINRAI_ACME_TOKEN, param4=JINRAI_ACME_VALUE',
          conn,
          "wait '$' '#'",
          'dq = \'"\'',
          `sprintf2 cmd "printf 'update add _acme-challenge.%s. 60 TXT %s%s%s\\nsend\\n' | ${nsPrefix}" param2 dq param4 dq`,
          'sendln cmd',
          "wait '$' '#'",
          "sendln 'exit'",
          'closett',
          'end',
          ''
        ].join('\n')
      },
      {
        fileName: 'acme-cleanup.ttl',
        description: '別 Linux DNS サーバー nsupdate 削除用 Tera Term マクロ (.ttl)',
        content: [
          '; JinraiFTPD ACME DNS-01 Cleanup Macro (Tera Term + nsupdate)',
          '; 引数: param2=JINRAI_ACME_DOMAIN, param3=JINRAI_ACME_TOKEN, param4=JINRAI_ACME_VALUE',
          conn,
          "wait '$' '#'",
          'dq = \'"\'',
          `sprintf2 cmd "printf 'update delete _acme-challenge.%s. TXT %s%s%s\\nsend\\n' | ${nsPrefix}" param2 dq param4 dq`,
          'sendln cmd',
          "wait '$' '#'",
          "sendln 'exit'",
          'closett',
          'end',
          ''
        ].join('\n')
      }
    ];
    securityNotice = buildTeraTermSecurityNotice(v('acme-hb-tt-auth') || 'KeyFile', v('acme-hb-tt-passfile'));
  } else {
    const common = [
      "$ErrorActionPreference = 'Stop'",
      '$Domain        = $env:JINRAI_ACME_DOMAIN',
      '$Token         = $env:JINRAI_ACME_TOKEN',
      '$Value         = $env:JINRAI_ACME_VALUE',
      '$ChallengeType = $env:JINRAI_ACME_CHALLENGE_TYPE',
      `# Expected challenge type: ${challengeType}`
    ].join('\n');
    files = [
      {
        fileName: 'acme-create.ps1',
        description: '汎用外部フック認証開始スクリプト (PowerShell)',
        content: `# JinraiFTPD ACME External Hook (Create) - Generic Custom Template\n${common}\nWrite-Output "[JinraiFTPD] Create hook: type=$ChallengeType domain=$Domain token=$Token"\n# TODO: Implement external DNS API / Web server challenge provisioning logic here.\n`
      },
      {
        fileName: 'acme-cleanup.ps1',
        description: '汎用外部フッククリーンアップスクリプト (PowerShell)',
        content: `# JinraiFTPD ACME External Hook (Cleanup) - Generic Custom Template\n${common}\nWrite-Output "[JinraiFTPD] Cleanup hook: type=$ChallengeType domain=$Domain token=$Token"\n# TODO: Implement challenge record / file cleanup logic here.\n`
      }
    ];
  }

  return { challengeType, files, securityNotice };
}

/**
 * [renderAcmeHookBuilder] 外部フック生成ビルダーのテンプレート別入力欄およびプレビューを再描画します。
 * @returns {void} なし
 */
function renderAcmeHookBuilder() {
  const tpl = v('acme-hook-template') || 'WindowsDns';
  const isWinBind = tpl === 'WindowsDns' || tpl === 'BindNsupdate';
  const isHttp = tpl === 'HttpRemoteTransfer';
  const isTera = tpl === 'TeraTermHttp01' || tpl === 'TeraTermDns01';
  const isGeneric = tpl === 'GenericCustom';

  document.getElementById('acme-hb-params-winbind')?.classList.toggle('hidden', !isWinBind);
  document.querySelectorAll('.acme-hb-bind-only').forEach(el => el.classList.toggle('hidden', tpl !== 'BindNsupdate'));
  document.getElementById('acme-hb-params-http')?.classList.toggle('hidden', !isHttp);
  document.getElementById('acme-hb-scp-key-row')?.classList.toggle('hidden', v('acme-hb-http-method') !== 'Scp');
  document.getElementById('acme-hb-params-teraterm')?.classList.toggle('hidden', !isTera);
  const ttAuthMode = v('acme-hb-tt-auth') || 'KeyFile';
  document.getElementById('acme-hb-tt-key-row')?.classList.toggle('hidden', ttAuthMode !== 'KeyFile');
  const passFileLabelEl = document.getElementById('acme-hb-tt-passfile-label');
  if (passFileLabelEl) {
    passFileLabelEl.textContent = ttAuthMode === 'Password'
      ? 'パスワード保存ファイル(任意):'
      : 'パスフレーズ保存ファイル(任意):';
  }
  const passFileHintEl = document.getElementById('acme-hb-tt-passfile-hint');
  if (passFileHintEl) {
    passFileHintEl.textContent = ttAuthMode === 'Password'
      ? 'Tera Term の getpassword で使用するパスワードファイルのパスを指定すると、暗号化保存ファイル経由で接続します。未作成の場合は初回実行時に Tera Term 側で入力ダイアログが表示され、暗号化保存されます。空欄時は手動プレースホルダーが出力されます。'
      : '秘密鍵にパスフレーズがある場合、Tera Term の getpassword で使用するパスワードファイルのパスを指定します。未作成の場合は初回実行時に Tera Term 側で入力ダイアログが表示され、暗号化保存されます。パスフレーズなしの鍵の場合は空欄にしてください。';
  }
  document.getElementById('acme-hb-tt-webroot-row')?.classList.toggle('hidden', tpl !== 'TeraTermHttp01');
  document.getElementById('acme-hb-tt-tsig-row')?.classList.toggle('hidden', tpl !== 'TeraTermDns01');
  document.getElementById('acme-hb-params-generic')?.classList.toggle('hidden', !isGeneric);

  const generated = generateAcmeHookScripts();
  lastGeneratedHookFiles = generated.files;

  const secEl = document.getElementById('acme-hb-security-notice');
  if (secEl) secEl.textContent = generated.securityNotice;

  const previewEl = document.getElementById('acme-hb-files-preview');
  if (!previewEl) return;
  previewEl.innerHTML = generated.files.map((f, idx) => `
    <div class="acme-script-file-card">
      <div class="u-st-342">
        <div>
          <strong class="u-st-238"><code>${esc(f.fileName)}</code></strong>
          <span class="muted u-st-054">${esc(f.description)}</span>
        </div>
        <div>
          <button type="button" class="small" data-ui-click="copyGeneratedHookFile" data-ui-arg0="${esc(idx)}">コピー</button>
          <button type="button" class="small u-st-408" data-ui-click="downloadGeneratedHookFile" data-ui-arg0="${esc(idx)}">ダウンロード</button>
        </div>
      </div>
      <pre class="acme-script-code">${esc(f.content)}</pre>
    </div>
  `).join('');
}

/**
 * [copyGeneratedHookFile] 生成されたフックスクリプトの指定ファイル本文をクリップボードへコピーします。
 * @param {number} index - ファイルインデックス
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function copyGeneratedHookFile(index) {
  const f = lastGeneratedHookFiles[index];
  if (!f) return;
  await copyTextWithFeedback(f.content);
  const msgEl = document.getElementById('acme-hb-apply-msg');
  if (msgEl) {
    msgEl.classList.remove('js-text-warn', 'js-text-err');
    msgEl.classList.add('js-text-ok');
    msgEl.textContent = `${f.fileName} の内容をクリップボードへコピーしました。`;
  }
}

/**
 * [downloadGeneratedHookFile] 生成されたフックスクリプトファイルをブラウザからダウンロード保存します（.ps1 は UTF-8 BOM 付与）。
 * @param {number} index - ファイルインデックス
 * @returns {void} なし
 */
function downloadGeneratedHookFile(index) {
  const f = lastGeneratedHookFiles[index];
  if (!f) return;
  const isPs1 = String(f.fileName || '').toLowerCase().endsWith('.ps1');
  const parts = isPs1 ? [new Uint8Array([0xEF, 0xBB, 0xBF]), f.content] : [f.content];
  const blob = new Blob(parts, { type: 'text/plain;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = f.fileName;
  document.body.appendChild(a);
  a.click();
  document.body.removeChild(a);
  setTimeout(() => URL.revokeObjectURL(url), 1000);
  const msgEl = document.getElementById('acme-hb-apply-msg');
  if (msgEl) {
    msgEl.classList.remove('js-text-warn', 'js-text-err');
    msgEl.classList.add('js-text-ok');
    msgEl.textContent = `${f.fileName} をダウンロードしました。`;
  }
}

/**
 * [applyHookDeployPaths] 配置先フォルダから create/cleanup スクリプトパスを自動生成しモード A のフック設定欄へ反映します。
 * @returns {void} なし
 */
function applyHookDeployPaths() {
  const rawDir = v('acme-hook-deploy-dir').trim() || 'C:\\JinraiFTPD\\scripts';
  const isPosix = rawDir.startsWith('/');
  const sep = isPosix ? '/' : '\\';
  const normalizedDir = isPosix
    ? (rawDir === '/' ? '/' : rawDir.replace(/[\\/]+$/, ''))
    : rawDir.replace(/[\\/]+$/, '');
  const createPath = normalizedDir === '/' ? '/acme-create.ps1' : `${normalizedDir}${sep}acme-create.ps1`;
  const cleanupPath = normalizedDir === '/' ? '/acme-cleanup.ps1' : `${normalizedDir}${sep}acme-cleanup.ps1`;
  const ct = resolveHookTemplateChallengeType(v('acme-hook-template') || 'WindowsDns');

  const createEl = document.getElementById('acme-hook-create');
  const cleanupEl = document.getElementById('acme-hook-cleanup');
  const ctypeEl = document.getElementById('acme-hook-ctype');
  if (createEl) createEl.value = createPath;
  if (cleanupEl) cleanupEl.value = cleanupPath;
  if (ctypeEl) ctypeEl.value = ct;

  const msgEl = document.getElementById('acme-hb-apply-msg');
  if (msgEl) {
    msgEl.classList.remove('js-text-warn', 'js-text-err');
    msgEl.classList.add('js-text-ok');
    msgEl.textContent = `フック設定へ自動セットしました (${ct}): create=${createPath} / cleanup=${cleanupPath}`;
  }
  showCertFeedback(`外部フック設定へ配置パスを反映しました (${ct})`, false);
  void saveAcmeWizardDraftNow();
}
