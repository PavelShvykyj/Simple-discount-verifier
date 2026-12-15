using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SimpleDiscountVerifier.Api.Application.Admin;
using SimpleDiscountVerifier.Api.Application.Certificates;
using SimpleDiscountVerifier.Api.Application.CustomerProfiles;
using SimpleDiscountVerifier.Api.Application.Pos;
using SimpleDiscountVerifier.Api.Application.Redemptions;
using SimpleDiscountVerifier.Api.Application.Sms;
using SimpleDiscountVerifier.Api.Application.System;
using SimpleDiscountVerifier.Api.Domain.Shared;
using SimpleDiscountVerifier.Api.Functions.Http;
using SimpleDiscountVerifier.Api.Infrastructure;
using SimpleDiscountVerifier.Api.Infrastructure.Options;
using SimpleDiscountVerifier.Api.Infrastructure.Sms;
using SimpleDiscountVerifier.Api.Infrastructure.Storage;
using SimpleDiscountVerifier.Api.Infrastructure.Turnstile;
using SimpleDiscountVerifier.Api.Storage;

var host = new HostBuilder()
    .ConfigureFunctionsWorkerDefaults(builder =>
    {
        builder.UseMiddleware<GlobalExceptionMiddleware>();
    })
    .ConfigureServices((context, services) =>
    {
        services.AddBackendOptions(context.Configuration);
        services.AddBackendStorage();
        services.AddSingleton<AdminCustomerProfileService>();
        services.AddSingleton<AdminSupportService>();
        services.AddSingleton<CertificateTransitionService>();
        services.AddSingleton<CertificateReturnService>();
        services.AddSingleton<PosBarcodeValidationService>();
        services.AddSingleton<PosCustomerProfileLookupService>();
        services.AddSingleton<PosHmacAuthenticationService>();
        services.AddSingleton<PublicRedemptionService>();
        services.AddSingleton<SystemCleanupService>();
        services.AddSingleton<CertificateHistoryCleanupService>();
        services.AddSingleton<HttpClient>();
        services.AddSingleton<ISmsSender, SmsFlyClient>();
        services.AddSingleton<ITurnstileVerifier, CloudflareTurnstileVerifier>();
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IScannerSurveyTableWriter, ScannerSurveyTableWriter>();
    })
    .Build();

host.Run();
