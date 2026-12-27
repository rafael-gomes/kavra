#!/usr/bin/env sh
# Gera os pacotes de instalacao do Kavra para desktop em pacotes/ (cada um com o .sha256 ao lado):
#   linux    Kavra-<versao>-linux-x64.tar.gz       extrai e da dois cliques em Instalar-Kavra (assistente grafico, por usuario)
#   deb      kavra_<versao>_amd64.deb              Debian, Ubuntu, Mint...
#   rpm      kavra-<versao>-1.x86_64.rpm           Fedora, openSUSE, RHEL...
#   arch     kavra-<versao>-1-x86_64.pkg.tar.zst   Arch, CachyOS, Manjaro...
#   windows  Instalar-Kavra-<versao>.exe           instalador do Windows (Inno Setup)
#   macos    Kavra-<versao>-macos-arm64.dmg e -x64.dmg   imagem de disco com Kavra.app (so roda em um Mac; fica FORA do
#            padrao: peca explicitamente. Assinatura/notarizacao: variaveis KAVRA_MAC_IDENTITY e KAVRA_MAC_NOTARY_PROFILE)
# O usuario escolhe como instalar.
#
# O .NET publica para os dois sistemas a partir de qualquer um (autocontido: o usuario nao precisa do .NET).
# deb/rpm/arch sao montados com o fpm e o Windows com o Inno Setup, ambos em conteineres Docker (sem Docker,
# esses alvos sao pulados com aviso; o tar.gz nao precisa de Docker). Com KAVRA_ISCC (caminho do ISCC.exe, no Git Bash
# do Windows) o instalador usa o Inno Setup instalado, sem Docker: e assim que o GitHub Actions gera o oficial.
#
# Uso: ./packaging/empacotar.sh [linux|appimage|deb|rpm|arch|windows|macos]...   (sem argumento: todos, menos macos)
# A versao vem de packaging/VERSAO. Gere DEPOIS do commit final: o pacote leva o carimbo do commit.
set -eu

PASTA=$(cd "$(dirname "$0")" && pwd)
RAIZ=$(cd "$PASTA/.." && pwd)
VERSAO=$(tr -d ' \n\r' < "$PASTA/VERSAO")
PACOTES="$RAIZ/pacotes"
BUILD="$RAIZ/build-pacotes"
ALVOS=${*:-"linux appimage deb rpm arch windows"}
IMAGEM_INNO="amake/innosetup:latest"
IMAGEM_FPM="kavra-fpm:1"
IMAGEM_APPIMAGE="kavra-appimage:1"

for alvo in $ALVOS; do
    case "$alvo" in linux | appimage | deb | rpm | arch | windows | macos) ;; *) echo "Alvo invalido: $alvo (use linux, appimage, deb, rpm, arch, windows ou macos)" >&2; exit 1 ;; esac
done

# Sempre do zero: nada de restos de builds antigos misturados nos pacotes. Só ARQUIVOS são apagados:
# pastas em pacotes/ (por exemplo, um pacote que o usuário extraiu para testar) nunca são tocadas.
rm -rf "$BUILD"
mkdir -p "$PACOTES"
apagar() { find "$PACOTES" -maxdepth 1 -type f \( "$@" \) -delete; }
for alvo in $ALVOS; do
    case "$alvo" in
        linux) apagar -name 'Kavra-*-linux-x64.tar.gz*' -o -name 'Kavra-linux-x64*' ;;
        appimage) apagar -name 'Kavra-*.AppImage*' ;;
        deb) apagar -name 'kavra_*.deb*' ;;
        rpm) apagar -name 'kavra-*.rpm*' ;;
        arch) apagar -name 'kavra-*.pkg.tar.zst*' ;;
        windows) apagar -name 'Instalar-Kavra*.exe*' ;;
        macos) apagar -name 'Kavra-*-macos-*' ;;
    esac
done
# Arquivos de nomes antigos do app (MeuKeepass, Kofre) e das versoes antigas do empacotador.
apagar -name 'MeuKeepass*' -o -name 'Kofre*' -o -name 'Instalar-MeuKeepass*' -o -name 'Instalar-Kofre*' -o -name 'LEIA-ME-*.txt'

# Carimba o commit na versão (aparece em Configurações): um pacote velho se reconhece na hora.
REV=$(git -C "$RAIZ" rev-parse --short HEAD 2>/dev/null || echo "sem-git")
if [ -n "$(git -C "$RAIZ" status --porcelain 2>/dev/null)" ]; then
    REV="$REV-modificado"
    echo "Aviso: há alterações não commitadas; o pacote leva o carimbo $REV." >&2
fi

publicar() { # $1 = RID (uma vez só por execução)
    [ -d "$BUILD/$1" ] && return 0
    dotnet publish "$RAIZ/App.Desktop/App.Desktop.csproj" -c Release -r "$1" --self-contained true \
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
        -p:DebugType=None -p:Version="$VERSAO" -p:SourceRevisionId="$REV" -o "$BUILD/$1" --nologo -v quiet
}

# macOS nao tem sha256sum; o shasum faz o mesmo (mesmo formato de saida).
hash_de() { (cd "$PACOTES" && { if command -v sha256sum >/dev/null 2>&1; then sha256sum "$1"; else shasum -a 256 "$1"; fi; } > "$1.sha256"); }

tem_docker() { command -v docker >/dev/null 2>&1 || { echo "Docker nao encontrado: pulei $1." >&2; return 1; }; }

# Copia só o que a extensão de navegador precisa para rodar (sem testes, node_modules nem package.json).
copiar_extensao() { # $1 = pasta de destino (vira .../extensao-navegador)
    mkdir -p "$1/icons"
    for f in manifest.json background.js fill.js popup.html popup.js popup.css; do cp "$RAIZ/extensao-navegador/$f" "$1/$f"; done
    cp "$RAIZ"/extensao-navegador/icons/*.png "$1/icons/"
    find "$1" -type d -exec chmod 755 {} + && find "$1" -type f -exec chmod 644 {} +
}

empacotar_linux() {
    publicar linux-x64
    NOME="Kavra-$VERSAO-linux-x64"
    DIST="$BUILD/$NOME"
    rm -rf "$DIST" && mkdir -p "$DIST"
    # O instalador é o próprio executável do Kavra: aberto com o nome "Instalar-Kavra" (dois cliques) mostra o assistente.
    cp "$BUILD/linux-x64/Kavra" "$DIST/Instalar-Kavra"
    copiar_extensao "$DIST/extensao-navegador"
    cp "$PASTA/LEIA-ME-linux.txt" "$DIST/LEIA-ME.txt"
    chmod 755 "$DIST/Instalar-Kavra"
    chmod 644 "$DIST/LEIA-ME.txt"
    tar -czf "$PACOTES/$NOME.tar.gz" -C "$BUILD" "$NOME"
    hash_de "$NOME.tar.gz"
}

# Um arquivo só, que roda sem instalar. O appimagetool e o runtime vêm da imagem (versões e somas em appimage/Dockerfile).
empacotar_appimage() {
    tem_docker appimage || return 0
    publicar linux-x64
    DIR="$BUILD/Kavra.AppDir"
    rm -rf "$DIR" && mkdir -p "$DIR/usr/lib/kavra" "$DIR/usr/lib/icu" "$DIR/usr/share/metainfo"
    cp "$PASTA/appimage/AppRun" "$DIR/AppRun"
    cp "$BUILD/linux-x64/Kavra" "$DIR/usr/lib/kavra/Kavra"
    chmod 755 "$DIR/AppRun" "$DIR/usr/lib/kavra/Kavra"
    copiar_extensao "$DIR/usr/lib/kavra/extensao-navegador"
    sed 's|^Exec=.*|Exec=Kavra|' "$PASTA/linux-pkg/kavra.desktop" > "$DIR/kavra.desktop"
    cp "$PASTA/linux-pkg/kavra.metainfo.xml" "$DIR/usr/share/metainfo/kavra.metainfo.xml"
    rsvg-convert -w 256 -h 256 "$PASTA/icone/icone-desktop.svg" -o "$DIR/kavra.png"
    ln -s kavra.png "$DIR/.DirIcon"
    ARQ="Kavra-$VERSAO-x86_64.AppImage"
    docker image inspect "$IMAGEM_APPIMAGE" >/dev/null 2>&1 || docker build -q -t "$IMAGEM_APPIMAGE" "$PASTA/appimage" >/dev/null
    docker run --rm --user "$(id -u):$(id -g)" -e HOME=/tmp -e ARCH=x86_64 -e APPIMAGE_EXTRACT_AND_RUN=1 \
        -v "$DIR:/AppDir" -v "$PACOTES:/saida" "$IMAGEM_APPIMAGE" sh -euc '
            for l in uc i18n data; do cp -L "/usr/lib/x86_64-linux-gnu/libicu$l.so.72" /AppDir/usr/lib/icu/; done
            cp /usr/share/doc/libicu72/copyright /AppDir/usr/lib/icu/LICENCA-ICU.txt
            /opt/appimagetool --no-appstream --runtime-file /opt/runtime /AppDir "/saida/$1"' sh "$ARQ" >"$BUILD/appimage.log" 2>&1 \
        || { cat "$BUILD/appimage.log" >&2; exit 1; }
    chmod 755 "$PACOTES/$ARQ"
    hash_de "$ARQ"
}

# Pasta com a árvore de arquivos do sistema (/opt, /usr) que deb, rpm e arch instalam.
montar_raiz() {
    publicar linux-x64
    RAIZ_PKG="$BUILD/pkgroot"
    [ -d "$RAIZ_PKG" ] && return 0
    mkdir -p "$RAIZ_PKG/opt/kavra" "$RAIZ_PKG/usr/bin" "$RAIZ_PKG/usr/share/applications" "$RAIZ_PKG/usr/share/metainfo"
    cp "$BUILD/linux-x64/Kavra" "$RAIZ_PKG/opt/kavra/Kavra"
    chmod 755 "$RAIZ_PKG/opt/kavra/Kavra"
    ln -s ../../opt/kavra/Kavra "$RAIZ_PKG/usr/bin/kavra"
    copiar_extensao "$RAIZ_PKG/opt/kavra/extensao-navegador"
    cp "$PASTA/linux-pkg/kavra.desktop" "$RAIZ_PKG/usr/share/applications/kavra.desktop"
    cp "$PASTA/linux-pkg/kavra.metainfo.xml" "$RAIZ_PKG/usr/share/metainfo/kavra.metainfo.xml"
    for n in 16 24 32 48 64 128 256 512; do
        mkdir -p "$RAIZ_PKG/usr/share/icons/hicolor/${n}x${n}/apps"
        rsvg-convert -w "$n" -h "$n" "$PASTA/icone/icone-desktop.svg" -o "$RAIZ_PKG/usr/share/icons/hicolor/${n}x${n}/apps/kavra.png"
    done
    find "$RAIZ_PKG" -type d -exec chmod 755 {} +
    find "$RAIZ_PKG/usr/share" -type f -exec chmod 644 {} +
}

# $1 = formato do fpm (deb|rpm|pacman), $2 = arquitetura, $3 = arquivo de saída, resto = opções do formato
fpm_pacote() {
    formato=$1; arq=$2; saida=$3; shift 3
    docker image inspect "$IMAGEM_FPM" >/dev/null 2>&1 || docker build -q -t "$IMAGEM_FPM" "$PASTA/linux-pkg" >/dev/null
    docker run --rm --user "$(id -u):$(id -g)" -e HOME=/tmp \
        -v "$BUILD/pkgroot:/pkgroot:ro" -v "$PASTA/linux-pkg/post.sh:/post.sh:ro" -v "$PACOTES:/saida" \
        "$IMAGEM_FPM" fpm -s dir -t "$formato" -n kavra -v "$VERSAO" --iteration 1 -a "$arq" \
        --license "GPL-3.0-or-later" --maintainer "Rafael Gomes de Oliveira" \
        --description "Gerenciador de senhas compativel com KeePass (KDBX), para desktop. Build $REV." \
        --after-install /post.sh --after-remove /post.sh \
        "$@" -C /pkgroot -p "/saida/$saida" . >/dev/null
    hash_de "$saida"
}

# O .NET precisa da ICU para abrir o app, e o ldd nao mostra isso (ela e carregada em tempo de execucao).
# No Debian/Ubuntu o nome do pacote muda a cada versao: basta uma das alternativas.
ICU_DEB="libicu80 | libicu79 | libicu78 | libicu77 | libicu76 | libicu74 | libicu72 | libicu70"

empacotar_deb() {
    tem_docker deb || return 0
    montar_raiz
    fpm_pacote deb amd64 "kavra_${VERSAO}_amd64.deb" -d libfontconfig1 -d libx11-6 -d libice6 -d libsm6 -d "$ICU_DEB" --deb-recommends libsecret-tools
}

empacotar_rpm() {
    tem_docker rpm || return 0
    montar_raiz
    # Pelo nome da biblioteca, e nao do pacote: no Fedora e "libX11", no openSUSE e "libX11-6".
    fpm_pacote rpm x86_64 "kavra-${VERSAO}-1.x86_64.rpm" \
        -d fontconfig -d libicu -d 'libX11.so.6()(64bit)' -d 'libICE.so.6()(64bit)' -d 'libSM.so.6()(64bit)'
}

empacotar_arch() {
    tem_docker arch || return 0
    montar_raiz
    fpm_pacote pacman x86_64 "kavra-${VERSAO}-1-x86_64.pkg.tar.zst" -d fontconfig -d libx11 -d libice -d libsm -d icu
}

empacotar_windows() {
    [ -n "${KAVRA_ISCC:-}" ] || tem_docker windows || return 0
    publicar win-x64
    # O Inno roda como usuário próprio (xclient): pasta de trabalho aberta para escrita.
    TRABALHO=$(mktemp -d)
    trap 'rm -rf "$TRABALHO"' EXIT
    mkdir -p "$TRABALHO/dist" "$TRABALHO/instalador"
    cp "$BUILD/win-x64/Kavra.exe" "$PASTA/icone/app.ico" "$TRABALHO/dist/"
    copiar_extensao "$TRABALHO/dist/extensao-navegador"
    cp "$PASTA/instalador-windows.iss" "$TRABALHO/"
    chmod -R 777 "$TRABALHO"
    if [ -n "${KAVRA_ISCC:-}" ]; then
        W=$(cygpath -w "$TRABALHO")
        # Sem isto o Git Bash "corrige" as opcoes /D e /O como se fossem caminhos.
        MSYS2_ARG_CONV_EXCL='*' "$KAVRA_ISCC" "/DVersao=$VERSAO" "/DVersaoCompleta=$VERSAO+$REV" "/DDist=$W\\dist" "/O$W\\instalador" "$W\\instalador-windows.iss"
    else
        docker run --rm -v "$TRABALHO:/work" "$IMAGEM_INNO" \
            "/DVersao=$VERSAO" "/DVersaoCompleta=$VERSAO+$REV" "/DDist=Z:\\work\\dist" "/OZ:\\work\\instalador" instalador-windows.iss
    fi
    EXE="Instalar-Kavra-$VERSAO.exe"
    [ -f "$TRABALHO/instalador/$EXE" ] || { echo "O Inno Setup nao gerou $EXE" >&2; exit 1; }
    cp "$TRABALHO/instalador/$EXE" "$PACOTES/$EXE"
    hash_de "$EXE"
    rm -rf "$TRABALHO"
    trap - EXIT
}

# macOS: precisa ser feito em um Mac. O .NET nao assina o executavel quando publica de outro sistema, e o Apple Silicon
# mata binario sem assinatura (nem a ad-hoc serve se faltar). O codesign, o hdiutil e o notarytool so existem la.
# Sem KAVRA_MAC_IDENTITY (ex.: "Developer ID Application: Nome (TIME)") assina so ad-hoc: roda no seu Mac, mas
# em outros o Gatekeeper reclama (clique direito > Abrir). Com KAVRA_MAC_NOTARY_PROFILE (perfil do
# `xcrun notarytool store-credentials`) tambem notariza e grampeia o ticket.
empacotar_macos_arq() { # $1 = arquitetura do pacote (arm64|x64)
    rid="osx-$1"
    out="$BUILD/$rid"
    dotnet publish "$RAIZ/App.Desktop/App.Desktop.csproj" -c Release -r "$rid" --self-contained true \
        -p:DebugType=None -p:Version="$VERSAO" -p:SourceRevisionId="$REV" -o "$out" --nologo -v quiet
    APP="$BUILD/macos-$1/Kavra.app"
    rm -rf "$BUILD/macos-$1" && mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
    cp -R "$out"/. "$APP/Contents/MacOS/"
    chmod 755 "$APP/Contents/MacOS/Kavra"
    sed "s/@VERSAO@/$VERSAO/g" "$PASTA/macos/Info.plist.modelo" > "$APP/Contents/Info.plist"
    cp "$PASTA/icone/app.icns" "$APP/Contents/Resources/app.icns"
    copiar_extensao "$APP/Contents/Resources/extensao-navegador"

    if [ -n "${KAVRA_MAC_IDENTITY:-}" ]; then
        codesign --force --deep --timestamp --options runtime --entitlements "$PASTA/macos/Kavra.entitlements" \
            -s "$KAVRA_MAC_IDENTITY" "$APP"
    else
        echo "Aviso: sem KAVRA_MAC_IDENTITY; assinatura ad-hoc (so para uso proprio)." >&2
        codesign --force --deep -s - "$APP"
    fi
    codesign --verify --deep --strict "$APP"

    DMG="Kavra-$VERSAO-macos-$1.dmg"
    STAGE="$BUILD/macos-$1/dmg"
    mkdir -p "$STAGE" && cp -R "$APP" "$STAGE/" && ln -s /Applications "$STAGE/Applications"
    hdiutil create -volname "Kavra $VERSAO" -srcfolder "$STAGE" -ov -format UDZO "$PACOTES/$DMG" >/dev/null
    if [ -n "${KAVRA_MAC_IDENTITY:-}" ]; then codesign --force --timestamp -s "$KAVRA_MAC_IDENTITY" "$PACOTES/$DMG"; fi
    if [ -n "${KAVRA_MAC_IDENTITY:-}" ] && [ -n "${KAVRA_MAC_NOTARY_PROFILE:-}" ]; then
        xcrun notarytool submit "$PACOTES/$DMG" --keychain-profile "$KAVRA_MAC_NOTARY_PROFILE" --wait
        xcrun stapler staple "$PACOTES/$DMG"
    fi
    hash_de "$DMG"
}

empacotar_macos() {
    [ "$(uname -s)" = "Darwin" ] || { echo "O pacote do macOS so pode ser gerado em um Mac (codesign/hdiutil). Pulei." >&2; return 0; }
    empacotar_macos_arq arm64
    empacotar_macos_arq x64
}

for alvo in $ALVOS; do
    echo "== Empacotando $alvo (versao $VERSAO, build $REV)"
    "empacotar_$alvo"
done

cp "$PASTA/LEIA-ME.txt" "$PACOTES/LEIA-ME.txt"
echo "Pacotes em $PACOTES"
ls -l "$PACOTES"
