#!/usr/bin/env python3
"""Gera os logos de marcas do Kavra a partir do Simple Icons (CC0 1.0).

Uso:
  1. Baixe o pacote npm numa versão fixa e confira o sha512 do registro:
       curl -sO https://registry.npmjs.org/simple-icons/-/simple-icons-16.37.0.tgz && tar -xzf simple-icons-16.37.0.tgz -C /tmp/si
  2. python3 -I tools/gerar-marcas.py /tmp/si/package 16.37.0
Entrada: tools/marcas.txt (slug|domínios separados por espaço|pacotes Android). Saída: App.UI/Styles/BrandIcons.axaml e
Vault.Core/Icons/BrandCatalog.g.cs. Só entram ícones sem licença própria ou CC0 (o Simple Icons marca exceções por ícone).
"""
import json, re, sys, os

pkg, ver = sys.argv[1], sys.argv[2]
raiz = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
data = {i['slug']: i for i in json.load(open(os.path.join(pkg, 'data', 'simple-icons.json')))}
rows = [l.rstrip('\n').split('|') for l in open(os.path.join(raiz, 'tools', 'marcas.txt'), encoding='utf-8') if l.strip()]
out, skip = [], []
for slug, doms, pkgs in rows:
    i = data.get(slug)
    if not i:
        skip.append(slug + ' (não existe)'); continue
    lic = i.get('license', {}).get('type')
    if lic not in (None, 'CC0-1.0'):
        skip.append(f'{slug} ({lic})'); continue
    svg = open(os.path.join(pkg, 'icons', slug + '.svg'), encoding='utf-8').read()
    d = re.findall(r'<path d="([^"]+)"', svg)
    assert len(d) == 1, slug
    assert re.fullmatch(r'[MmLlHhVvCcSsQqTtAaZz0-9 .,\-e]+', d[0]), slug
    out.append((slug, i['title'], i['hex'].upper(), doms.split(), pkgs.split(), d[0]))

ax = ['<!-- Logos de marcas: Simple Icons ' + ver + ' (https://simpleicons.org), CC0 1.0. As marcas pertencem aos donos; o logo só',
      '     identifica o serviço da entrada (ver docs/licenca.md). Gerado por tools/gerar-marcas.py. viewBox 0 0 24 24. -->',
      '<ResourceDictionary xmlns="https://github.com/avaloniaui"', '                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">']
ax += [f'    <StreamGeometry x:Key="Brand_{s}">{d}</StreamGeometry>' for s, t, h, dm, pk, d in out]
ax.append('</ResourceDictionary>')
open(os.path.join(raiz, 'App.UI', 'Styles', 'BrandIcons.axaml'), 'w', encoding='utf-8').write('\n'.join(ax) + '\n')

q = lambda xs: ', '.join('"' + x + '"' for x in xs)
cs = ['// Gerado por tools/gerar-marcas.py a partir do Simple Icons ' + ver + ' (CC0 1.0). Não editar à mão.', 'namespace Vault.Core.Icons;', '',
      '/// <summary>Logos de marcas embutidos: slug, nome, cor oficial, domínios e pacotes Android que identificam o serviço.</summary>',
      'public static partial class BrandCatalog', '{', '    public static readonly IReadOnlyList<Brand> All =', '    [']
cs += [f'        new("{s}", "{t}", "#{h}", [{q(dm)}], [{q(pk)}]),' for s, t, h, dm, pk, d in out]
cs += ['    ];', '}']
open(os.path.join(raiz, 'Vault.Core', 'Icons', 'BrandCatalog.g.cs'), 'w', encoding='utf-8').write('\n'.join(cs) + '\n')
print('incluídas', len(out), '| puladas:', ', '.join(skip) or 'nenhuma')
