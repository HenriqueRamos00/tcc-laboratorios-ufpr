using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using Portal.Adapters.BackendAuth;
using Portal.Adapters.BackendLab;
using Portal.Adapters.Quotes;
using Portal.Adapters.Salesforce;
using Portal.Api.Authentication;
using Portal.Api.Quotes;
using Portal.Application.Authentication.Ports.Outbound;
using Portal.Application.Quotes.Ports.Inbound;
using Portal.Application.Quotes.Ports.Outbound;
using Portal.Application.Quotes.UseCases;

namespace Portal.Api.Configuration;

public static class PortalSourceRegistration
{
    public static IServiceCollection AddPortalDataSource(
        this IServiceCollection services, IConfiguration configuration)
    {
        PortalOptions portal = configuration.GetSection(PortalOptions.SectionName).Get<PortalOptions>()
            ?? new PortalOptions();

        if (string.IsNullOrWhiteSpace(portal.DataSource))
            throw new InvalidOperationException("Configuração 'Portal:DataSource' não definida.");

        services.AddSingleton(portal);
        services.AddHttpContextAccessor();
        services.AddScoped<IQuoteCompanyScope, AuthenticatedQuoteCompanyScope>();

        return portal.DataSource switch
        {
            PortalOptions.BackendLabSource => AddBackendLab(services, configuration),
            PortalOptions.LactecSource => AddLactec(services, configuration, portal.UseDemoData),
            _ => throw new InvalidOperationException(
                $"Configuração 'Portal:DataSource' com valor desconhecido '{portal.DataSource}'.")
        };
    }

    private static IServiceCollection AddBackendLab(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IForRecordingClientDecisions, ForwardedClientDecisionRecording>();
        services.AddTransient<SpringBearerForwardingHandler>();
        services.AddScoped<SpringQuoteAuthenticationFilter>();
        services.Configure<MvcOptions>(options => options.Filters.AddService<SpringQuoteAuthenticationFilter>());

        services.AddOptions<BackendLabOptions>()
            .Bind(configuration.GetSection(BackendLabOptions.SectionName))
            .Validate(options => Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out Uri? uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                && string.IsNullOrEmpty(uri.UserInfo)
                && string.IsNullOrEmpty(uri.Query)
                && string.IsNullOrEmpty(uri.Fragment),
                "BackendLab:BaseUrl é obrigatório e deve ser uma URL HTTP ou HTTPS sem credenciais, query ou fragmento.")
            .ValidateOnStart();

        services.AddHttpClient<IQuoteRepository, SpringQuoteRepository>(ConfigureBackendLabHttpClient)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .AddHttpMessageHandler<SpringBearerForwardingHandler>();
        services.AddHttpClient<IQuoteDocumentRepository, SpringQuoteDocumentRepository>(ConfigureBackendLabHttpClient)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .AddHttpMessageHandler<SpringBearerForwardingHandler>();
        services.AddHttpClient<IClientDecisionSubmission, SpringClientDecisionSubmission>(ConfigureBackendLabHttpClient)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .AddHttpMessageHandler<SpringBearerForwardingHandler>();

        services.AddHttpClient<IClientAuthenticator, BackendLabAdapter>(ConfigureBackendLabHttpClient)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddHttpClient<BackendLabClientProfileAdapter>(ConfigureBackendLabHttpClient)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .AddHttpMessageHandler<SpringBearerForwardingHandler>();
        services.AddTransient<IClientProfileOperations>(provider =>
            provider.GetRequiredService<BackendLabClientProfileAdapter>());
        services.AddHttpClient<IClientPasswordRecovery, BackendLabPasswordRecoveryAdapter>(ConfigureBackendLabHttpClient)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

        return services;
    }

    private static void ConfigureBackendLabHttpClient(IServiceProvider provider, HttpClient client)
    {
        BackendLabOptions backendLab = provider.GetRequiredService<IOptions<BackendLabOptions>>().Value;
        client.BaseAddress = new Uri(backendLab.BaseUrl.TrimEnd('/') + "/");
        client.Timeout = TimeSpan.FromSeconds(10);
    }

    private static IServiceCollection AddLactec(
        IServiceCollection services, IConfiguration configuration, bool useDemoData)
    {
        services.AddScoped<IForRecordingClientDecisions, ClientDecisionRecording>();
        // A proposta escrita a mao continua valendo; o orcamento sem arquivo recebe a pagina
        // gerada a partir dele mesmo, para o botao de baixar nunca cair no vazio na demonstracao.
        services.AddScoped<IQuoteDocumentRepository>(provider =>
            new GeneratedQuoteDocumentRepository(
                provider.GetRequiredService<IQuoteRepository>(),
                new LocalQuoteDocumentRepository()));
        if (useDemoData)
            services.AddScoped<IQuoteRepository>(provider =>
                new FakeSalesforceQuoteRepository(provider.GetRequiredService<IQuoteCompanyScope>()));
        else
            services.AddSalesforceQuotes(configuration);

        services.AddOptions<BackendAuthOptions>()
            .Bind(configuration.GetSection(BackendAuthOptions.SectionName))
            .Validate(value => Uri.TryCreate(value.BaseUrl, UriKind.Absolute, out Uri? uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                && string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment),
                "BackendAuth:BaseUrl é obrigatório e deve ser uma URL HTTP ou HTTPS sem credenciais, query ou fragmento.")
            .Validate(value => !string.IsNullOrEmpty(value.ServiceToken) && Regex.IsMatch(value.ServiceToken, "^svc_[A-Za-z0-9_-]{43}$"),
                "BackendAuth:ServiceToken deve ser um token de serviço emitido pelo Backend Auth.")
            .Validate(value => !string.IsNullOrEmpty(value.ServiceCode) && Regex.IsMatch(value.ServiceCode, "^[a-z0-9]+(?:-[a-z0-9]+)*$"),
                "BackendAuth:ServiceCode é obrigatório e deve corresponder ao serviço autorizado.")
            .ValidateOnStart();
        services.AddSingleton(provider => provider.GetRequiredService<IOptions<BackendAuthOptions>>().Value);

        services.AddHttpClient<BackendAuthAdapter>((provider, client) =>
            {
                BackendAuthOptions backend = provider.GetRequiredService<IOptions<BackendAuthOptions>>().Value;
                client.BaseAddress = new Uri(backend.BaseUrl.TrimEnd('/') + "/");
                client.Timeout = TimeSpan.FromSeconds(10);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddTransient<IClientAuthenticator>(provider =>
            provider.GetRequiredService<BackendAuthAdapter>());
        services.AddTransient<IClientProfileOperations>(provider =>
            provider.GetRequiredService<BackendAuthAdapter>());
        services.AddTransient<IClientSessionStateVerifier>(provider =>
            provider.GetRequiredService<BackendAuthAdapter>());
        services.AddHttpClient<IClientPasswordRecovery, BackendAuthPasswordRecoveryAdapter>((provider, client) =>
            {
                BackendAuthOptions backend = provider.GetRequiredService<IOptions<BackendAuthOptions>>().Value;
                client.BaseAddress = new Uri(backend.BaseUrl.TrimEnd('/') + "/");
                client.Timeout = TimeSpan.FromSeconds(10);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddHttpClient<IClientEmailConfirmation, BackendAuthEmailConfirmationAdapter>((provider, client) =>
            {
                BackendAuthOptions backend = provider.GetRequiredService<IOptions<BackendAuthOptions>>().Value;
                client.BaseAddress = new Uri(backend.BaseUrl.TrimEnd('/') + "/");
                client.Timeout = TimeSpan.FromSeconds(10);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddPortalJwt(configuration);

        return services;
    }

    /// <summary>
    /// O Salesforce so existe para <c>lactec</c> sem dados de demonstracao, e por isso as
    /// credenciais so sao exigidas nesse caso. Registradas no Program, elas eram lidas em
    /// todas as composicoes e a falta delas so aparecia na primeira consulta, como 502.
    /// </summary>
    private static void AddSalesforceQuotes(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SalesforceOptions>()
            .Bind(configuration.GetSection(SalesforceOptions.SectionName))
            .Validate(value => Uri.TryCreate(value.Url, UriKind.Absolute, out Uri? uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps),
                "Salesforce:Url é obrigatório e deve ser uma URL HTTP ou HTTPS absoluta.")
            .Validate(value => !string.IsNullOrWhiteSpace(value.GrantType),
                "Salesforce:GrantType é obrigatório.")
            .Validate(value => !string.IsNullOrWhiteSpace(value.ClientId),
                "Salesforce:ClientId é obrigatório.")
            .Validate(value => !string.IsNullOrWhiteSpace(value.ClientSecret),
                "Salesforce:ClientSecret é obrigatório.")
            .ValidateOnStart();
        services.AddSingleton(provider => provider.GetRequiredService<IOptions<SalesforceOptions>>().Value);
        services.AddHttpClient<ISalesforceTokenClient, SalesforceTokenClient>();
        services.AddSingleton<ISalesforceTokenProvider, SalesforceTokenProvider>();
        services.AddHttpClient<IQuoteRepository, SalesforceQuoteRepository>(client =>
                client.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
    }
}
