using Vault.Core.Autofill;

namespace Vault.Core.Tests;

public sealed class FieldClassifierTests
{
    private const int TextNormal = 0x1, TextPassword = 0x81, TextWebPassword = 0xe1, TextEmail = 0x21, NumberPassword = 0x12;

    private static FormField F(string id, int inputType = TextNormal, string[]? hints = null, string? html = null,
        Dictionary<string, string>? attrs = null, string? idEntry = null, string? hint = null) =>
        new(id, hints ?? [], inputType, html, attrs, idEntry, hint);

    [Fact]
    public void App_nativo_com_dicas_de_autofill()
    {
        var form = FieldClassifier.Parse([
            F("u", hints: ["username"]), F("p", TextPassword, hints: ["password"]),
        ]);
        Assert.Equal("u", form.Username?.Id);
        Assert.Equal("p", form.Password?.Id);
    }

    [Fact]
    public void Pagina_web_no_navegador_pelos_atributos_html()
    {
        var form = FieldClassifier.Parse([
            F("busca", html: "search", attrs: new() { ["name"] = "q" }),
            F("email", html: "email", attrs: new() { ["name"] = "login" }),
            F("senha", html: "password", attrs: new() { ["name"] = "pwd" }),
            F("enviar", html: "submit"),
        ]);
        Assert.Equal("email", form.Username?.Id);
        Assert.Equal("senha", form.Password?.Id);
    }

    [Fact]
    public void App_sem_dicas_usa_inputType_e_nomes_em_portugues()
    {
        var form = FieldClassifier.Parse([
            F("cpf", idEntry: "edt_cpf"),
            F("senha", NumberPassword, idEntry: "edt_senha"),
        ]);
        Assert.Equal("cpf", form.Username?.Id);
        Assert.Equal("senha", form.Password?.Id);
    }

    [Fact]
    public void Usuario_sem_rotulo_e_o_campo_de_texto_antes_da_senha()
    {
        var form = FieldClassifier.Parse([F("a"), F("b"), F("p", TextWebPassword)]);
        Assert.Equal("b", form.Username?.Id);
    }

    [Fact]
    public void Login_em_duas_etapas_so_com_usuario()
    {
        var form = FieldClassifier.Parse([F("e", TextEmail, hint: "E-mail ou telefone")]);
        Assert.Equal("e", form.Username?.Id);
        Assert.Null(form.Password);
        Assert.True(form.IsLoginForm);
    }

    [Theory]
    [InlineData("passport_number")]
    [InlineData("search_box")]
    [InlineData("otp_code")]
    [InlineData("confirma_senha_captcha")]
    public void Nao_confunde_campos_que_nao_sao_login(string idEntry)
    {
        Assert.NotEqual(FieldKind.Password, FieldClassifier.Classify(F("x", idEntry: idEntry)));
    }

    [Fact]
    public void Codigo_de_uso_unico_nao_e_senha()
    {
        var f = F("otp", html: "text", attrs: new() { ["autocomplete"] = "one-time-code", ["name"] = "pin" });
        Assert.Equal(FieldKind.Other, FieldClassifier.Classify(f));
    }

    [Fact]
    public void Formulario_sem_login_nao_e_reconhecido()
    {
        Assert.False(FieldClassifier.Parse([F("busca", html: "search"), F("cidade", hint: "Cidade")]).IsLoginForm);
    }
}
