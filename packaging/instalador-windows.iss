; Instalador Windows do Kavra (Inno Setup 6). Gerado pelo empacotar.sh, que passa:
;   /DVersao=<versao>  /DVersaoCompleta=<versao+commit>  /DDist=<pasta com Kavra.exe>  /O<pasta de saida>
;
; Instala por usuario, sem administrador, em %LOCALAPPDATA%\Programs\Kavra. Os bancos e as
; configuracoes ficam fora da pasta (em %APPDATA%\Kavra), entao atualizar ou desinstalar
; nunca toca nos .kdbx do usuario.
;
; Mantido em ASCII; os textos do assistente vem traduzidos (BrazilianPortuguese.isl).

#ifndef Versao
  #error Passe /DVersao=<versao>
#endif
#ifndef VersaoCompleta
  #error Passe /DVersaoCompleta=<versao+commit>
#endif
#ifndef Dist
  #error Passe /DDist=<pasta com os arquivos>
#endif

[Setup]
; AppId fixo: instalar uma versao nova por cima atualiza em vez de duplicar. Nao mude.
AppId={{3B7A91E4-52C8-4D0F-A6E1-9C4D7F208B35}
AppName=Kavra
AppVersion={#Versao}
AppVerName=Kavra {#Versao}
VersionInfoVersion={#Versao}
; Mesma "versao do produto" do Kavra.exe: a assinatura de codigo exige o mesmo valor nos dois.
VersionInfoProductTextVersion={#VersaoCompleta}
DefaultDirName={autopf}\Kavra
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputBaseFilename=Instalar-Kavra-{#Versao}
SetupIconFile={#Dist}\app.ico
UninstallDisplayIcon={app}\Kavra.exe
UninstallDisplayName=Kavra
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; Assinatura de codigo, quando houver certificado (tira o aviso do SmartScreen):
; SignTool=assinar $f
; SignedUninstaller=yes

[Languages]
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "desktopicon"; Description: "Criar um atalho na area de trabalho"; Flags: unchecked
Name: "iniciar"; Description: "Abrir o Kavra ao entrar no Windows"; Flags: unchecked

[Files]
Source: "{#Dist}\Kavra.exe"; DestDir: "{app}"; Flags: ignoreversion
; Extensao de navegador (carregar "sem compactacao" nesta pasta; ver Configuracoes > Navegador)
Source: "{#Dist}\extensao-navegador\*"; DestDir: "{app}\extensao-navegador"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Kavra"; Filename: "{app}\Kavra.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\Kavra"; Filename: "{app}\Kavra.exe"; WorkingDir: "{app}"; Tasks: desktopicon
Name: "{userstartup}\Kavra"; Filename: "{app}\Kavra.exe"; WorkingDir: "{app}"; Tasks: iniciar

[InstallDelete]
Type: filesandordirs; Name: "{app}\extensao-navegador"

[Run]
Filename: "{app}\Kavra.exe"; Description: "Abrir o Kavra"; Flags: postinstall nowait skipifsilent

[Code]
// Atualizacao: fecha o Kavra em execucao antes de copiar, senao o .exe esta em uso.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Codigo: Integer;
begin
  Result := '';
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Kavra.exe', '', SW_HIDE, ewWaitUntilTerminated, Codigo);
end;
