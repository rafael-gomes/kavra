# Ferramentas para gerar .deb, .rpm e pacote do Arch a partir de uma pasta (fpm). Construída uma vez e reaproveitada.
FROM ruby:3.3-slim
RUN apt-get update \
 && apt-get install -y --no-install-recommends rpm libarchive-tools zstd binutils xz-utils tar gzip \
 && gem install --no-document fpm \
 && rm -rf /var/lib/apt/lists/*
