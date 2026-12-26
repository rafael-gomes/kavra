using System.Collections.Generic;

namespace Kavra.Controls;

/// <summary>
/// Os 69 ícones padrão do KeePass (<c>PwIcon</c>): número → recurso <c>KpIcon{n}</c> (Styles/KeePassIcons.axaml) e nome em
/// português para a busca da tela de escolher ícone. O número é o que fica gravado no banco.
/// </summary>
public static class KeePassIcons
{
    public sealed record Item(int Id, string Name, string Symbol)
    {
        public string ResourceKey => $"KpIcon{Id}";
    }

    public const int Key = 0, Folder = 48, Count = 69;

    public static readonly IReadOnlyList<Item> All =
    [
        new(0, "Chave", "key"),
        new(1, "Mundo (site)", "public"),
        new(2, "Aviso", "warning"),
        new(3, "Servidor", "dns"),
        new(4, "Pasta marcada", "folder_special"),
        new(5, "Conversa", "forum"),
        new(6, "Peças", "extension"),
        new(7, "Bloco de notas", "description"),
        new(8, "Rede", "lan"),
        new(9, "Identidade", "badge"),
        new(10, "Documento", "article"),
        new(11, "Câmera", "photo_camera"),
        new(12, "Sem fio (Wi-Fi)", "wifi"),
        new(13, "Várias chaves", "vpn_key"),
        new(14, "Energia", "bolt"),
        new(15, "Scanner", "scanner"),
        new(16, "Favorito da web", "travel_explore"),
        new(17, "Disco (CD)", "album"),
        new(18, "Monitor", "desktop_windows"),
        new(19, "E-mail", "mail"),
        new(20, "Configuração", "settings"),
        new(21, "Prancheta", "content_paste"),
        new(22, "Papel novo", "note_add"),
        new(23, "Tela (TV)", "tv"),
        new(24, "Energia (cuidado)", "electric_bolt"),
        new(25, "Caixa de entrada", "inbox"),
        new(26, "Disquete", "save"),
        new(27, "Unidade de disco", "hard_drive"),
        new(28, "Dúvida", "help"),
        new(29, "Terminal seguro", "terminal"),
        new(30, "Console", "code"),
        new(31, "Impressora", "print"),
        new(32, "Programas", "apps"),
        new(33, "Executar", "play_arrow"),
        new(34, "Ajustes", "tune"),
        new(35, "Computador", "computer"),
        new(36, "Arquivo", "archive"),
        new(37, "Banco", "account_balance"),
        new(38, "Windows", "window"),
        new(39, "Relógio", "schedule"),
        new(40, "Busca", "search"),
        new(41, "Bandeira", "flag"),
        new(42, "Memória", "memory"),
        new(43, "Lixeira", "delete"),
        new(44, "Nota", "sticky_note_2"),
        new(45, "Expirado", "event_busy"),
        new(46, "Informação", "info"),
        new(47, "Pacote", "inventory_2"),
        new(48, "Pasta", "folder"),
        new(49, "Pasta aberta", "folder_open"),
        new(50, "Pasta compactada", "folder_zip"),
        new(51, "Cadeado aberto", "lock_open"),
        new(52, "Cadeado", "lock"),
        new(53, "Marcado", "check_circle"),
        new(54, "Caneta", "edit"),
        new(55, "Imagem", "image"),
        new(56, "Livro", "menu_book"),
        new(57, "Lista", "list"),
        new(58, "Usuário", "person"),
        new(59, "Ferramenta", "build"),
        new(60, "Casa", "home"),
        new(61, "Estrela", "star"),
        new(62, "Tux (Linux)", "pets"),
        new(63, "Pena", "history_edu"),
        new(64, "Apple (iPhone)", "phone_iphone"),
        new(65, "Wiki", "language"),
        new(66, "Dinheiro", "payments"),
        new(67, "Certificado", "verified"),
        new(68, "Celular", "smartphone"),
    ];
}
