#!/bin/sh
set -eu

if ! getent group jinraiftpd >/dev/null 2>&1; then
  if command -v groupadd >/dev/null 2>&1; then
    groupadd -r jinraiftpd
  elif command -v addgroup >/dev/null 2>&1; then
    addgroup --system jinraiftpd
  fi
fi

if ! id -u jinraiftpd >/dev/null 2>&1; then
  if command -v useradd >/dev/null 2>&1; then
    useradd -r -M -g jinraiftpd -d /var/lib/jinraiftpd -s /usr/sbin/nologin jinraiftpd
  elif command -v adduser >/dev/null 2>&1; then
    adduser --system --ingroup jinraiftpd --no-create-home --home /var/lib/jinraiftpd --shell /usr/sbin/nologin jinraiftpd
  fi
fi

mkdir -p /var/lib/jinraiftpd /etc/jinraiftpd /var/log/jinraiftpd /var/cache/jinraiftpd /srv/ftp_mounts
chown -R jinraiftpd:jinraiftpd /var/lib/jinraiftpd /etc/jinraiftpd /var/log/jinraiftpd /var/cache/jinraiftpd /srv/ftp_mounts
chmod 0700 /var/lib/jinraiftpd
chmod 0750 /etc/jinraiftpd /var/log/jinraiftpd /var/cache/jinraiftpd /srv/ftp_mounts

if command -v setcap >/dev/null 2>&1 && [ -f /opt/jinraiftpd/jinraiftpd-engine ]; then
  setcap 'cap_net_bind_service=+ep' /opt/jinraiftpd/jinraiftpd-engine || true
fi

# Clean up legacy external wwwroot left over from v1.2.x or earlier (assets are now embedded in JinraiFTPD.Host)
if [ -d /opt/jinraiftpd/wwwroot ]; then
  rm -rf /opt/jinraiftpd/wwwroot
fi

if command -v systemctl >/dev/null 2>&1; then
  systemctl daemon-reload || true
fi

CONFIG_FILE="/etc/jinraiftpd/server-config.json"
if [ ! -f "$CONFIG_FILE" ]; then
  echo "JinraiFTPD 初回セットアップを実行してポート設定を行ってください: sudo /opt/jinraiftpd/JinraiFTPD.Host setup"
elif command -v systemctl >/dev/null 2>&1; then
  if systemctl is-active --quiet jinraiftpd.service; then
    systemctl try-restart jinraiftpd.service || true
  fi
fi
