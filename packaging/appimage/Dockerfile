# Ferramenta para gerar o AppImage: appimagetool e runtime em versões fixas, conferidos pela soma SHA-256, e a ICU que vai junto
# (o .NET precisa dela para abrir o app). O Debian 12 dá uma ICU compatível com distribuições que não são das mais novas.
FROM debian:12-slim
RUN apt-get update \
 && apt-get install -y --no-install-recommends ca-certificates curl file libicu72 desktop-file-utils \
 && rm -rf /var/lib/apt/lists/*
RUN curl -fsSL -o /opt/appimagetool https://github.com/AppImage/appimagetool/releases/download/1.9.1/appimagetool-x86_64.AppImage \
 && curl -fsSL -o /opt/runtime https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64 \
 && echo "ed4ce84f0d9caff66f50bcca6ff6f35aae54ce8135408b3fa33abfc3cb384eb0  /opt/appimagetool" | sha256sum -c - \
 && echo "2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d  /opt/runtime" | sha256sum -c - \
 && chmod 755 /opt/appimagetool
