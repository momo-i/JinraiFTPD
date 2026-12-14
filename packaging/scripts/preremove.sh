#!/bin/sh
set -eu

ACTION="${1:-}"

# RPM upgrade passes "1"; DEB upgrade/deconfigure passes "upgrade" / "deconfigure" / "failed-upgrade"
case "$ACTION" in
  1|upgrade|deconfigure|failed-upgrade)
    exit 0
    ;;
esac

# Full uninstall only (RPM "0", DEB "remove" / "purge"): preserve /var/lib/jinraiftpd data
if command -v systemctl >/dev/null 2>&1; then
  systemctl disable --now jinraiftpd.service || true
  systemctl daemon-reload || true
fi

