#!/usr/bin/env bash
# Gera as imagens e os GIFs do README (docs/imagens/) a partir da interface real, com bancos fictícios.
# Precisa do .NET SDK e do ffmpeg. Uso: ./tools/gerar-capturas.sh
set -euo pipefail
RAIZ=$(cd "$(dirname "$0")/.." && pwd)
SAIDA="$RAIZ/docs/imagens"
# O caminho dos bancos aparece nas imagens: pasta de nome fixo e curto, que não pode existir antes.
TRAB=/tmp/kavra-demo
mkdir "$TRAB"
trap 'rm -rf "$TRAB"' EXIT

KAVRA_DEMO="$TRAB" dotnet test "$RAIZ/tests/App.UI.Tests" --filter "FullyQualifiedName~DemoCaptureTests"

mkdir -p "$SAIDA"
# Paleta reduzida: interface chapada, a diferença não aparece e o arquivo cai para uma fração.
find "$SAIDA" \( -name "celular-*.png" -o -name "desktop-*.png" \) -delete
for f in "$TRAB"/*.png; do
    ffmpeg -v error -y -i "$f" -vf "split[a][b];[a]palettegen=stats_mode=single[p];[b][p]paletteuse=dither=none" \
        -frames:v 1 -update 1 -map_metadata -1 "$SAIDA/$(basename "$f")"
done
gif() { # $1 = filme, $2 = largura final
    ffmpeg -v error -y -f concat -i "$TRAB/filme-$1/quadros.txt" \
        -vf "fps=10,scale=$2:-1:flags=lanczos,split[a][b];[a]palettegen=max_colors=128[p];[b][p]paletteuse=dither=none:diff_mode=rectangle" \
        -loop 0 "$SAIDA/demo-$1.gif"
}
gif desktop 960
gif celular 360
du -ch "$SAIDA"/*.png "$SAIDA"/*.gif | tail -30
