#!/usr/bin/env sh
# Gera o APK de Release do Kavra assinado com a chave própria (ver App.Android/App.Android.csproj) e o coloca em
# pacotes/Kavra-<versao>-android.apk (+ .sha256). Gere DEPOIS do commit.
#   versionName = packaging/VERSAO;  versionCode = derivado da versão: X.Y.Z -> X*10000 + Y*100 + Z (1.0.0 = 10000), para não depender do histórico do git.
# Pré-requisito: ~/.config/kavra-assinatura/{kavra-release.jks,senha.txt}. Sem eles o script para (não assina com chave de teste).
set -eu

PASTA=$(cd "$(dirname "$0")" && pwd)
RAIZ=$(cd "$PASTA/.." && pwd)
VERSAO=$(tr -d ' \n\r' < "$PASTA/VERSAO")
CODIGO=$(echo "$VERSAO" | awk -F. 'NF==3 && $2<100 && $3<100 && /^[0-9.]+$/ {print $1*10000 + $2*100 + $3}')
[ -n "$CODIGO" ] || { echo "Versão inválida em packaging/VERSAO: $VERSAO (use X.Y.Z)" >&2; exit 1; }
CHAVES="${KAVRA_SIGNING_DIR:-$HOME/.config/kavra-assinatura}"
SAIDA="$RAIZ/pacotes/Kavra-$VERSAO-android.apk"

if [ ! -f "$CHAVES/kavra-release.jks" ] || [ ! -f "$CHAVES/senha.txt" ]; then
    echo "Chave de assinatura não encontrada em $CHAVES (kavra-release.jks e senha.txt)." >&2
    exit 1
fi
if [ -n "$(git -C "$RAIZ" status --porcelain)" ]; then
    echo "AVISO: há alterações sem commit; o APK não corresponde a um commit." >&2
fi

# apksigner precisa do java (o csproj procura o JDK em ~/.local/share/java/jdk-21 se JAVA_HOME não estiver definido)
[ -z "${JAVA_HOME:-}" ] && [ -d "$HOME/.local/share/java/jdk-21" ] && PATH="$HOME/.local/share/java/jdk-21/bin:$PATH"
APKSIGNER=$(ls -d "$HOME"/Android/Sdk/build-tools/*/apksigner 2>/dev/null | sort -V | tail -1)

mkdir -p "$RAIZ/pacotes"
# Sem isso um build incremental reaproveita um APK que ficou sem assinatura de uma falha anterior.
rm -f "$RAIZ"/App.Android/bin/Release/net10.0-android/dev.rafael.kavra*.apk "$SAIDA" "$SAIDA.sha256"
dotnet build "$RAIZ/App.Android/App.Android.csproj" -c Release -f net10.0-android -t:SignAndroidPackage \
    -p:KavraSigningDir="$CHAVES" -p:ApplicationVersion="$CODIGO" -p:ApplicationDisplayVersion="$VERSAO" -nologo -v:q
cp "$RAIZ/App.Android/bin/Release/net10.0-android/dev.rafael.kavra-Signed.apk" "$SAIDA"

# Confere a assinatura: tem de verificar e ser a chave do Kavra (não a de depuração).
INFO=$("$APKSIGNER" verify --print-certs "$SAIDA") || { rm -f "$SAIDA"; echo "APK sem assinatura válida; removido." >&2; exit 1; }
case "$INFO" in *"CN=Kavra"*) ;; *) rm -f "$SAIDA"; echo "APK não foi assinado com a chave do Kavra; removido." >&2; exit 1 ;; esac
echo "$INFO" | grep "SHA-256"
(cd "$RAIZ/pacotes" && sha256sum "$(basename "$SAIDA")" > "$(basename "$SAIDA").sha256")
echo "Gerado: $SAIDA (versão $VERSAO, código $CODIGO)"
