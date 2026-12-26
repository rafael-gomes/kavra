#!/bin/sh
# Depois de instalar ou remover: faz o menu e o ícone aparecerem (ou sumirem) na hora. Melhor esforço.
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database -q /usr/share/applications 2>/dev/null || true
command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor 2>/dev/null || true
exit 0
