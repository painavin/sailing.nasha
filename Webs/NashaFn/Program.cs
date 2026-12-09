/*
 * Module Name
 *
 *      Program.cs
 *
 * Abstract
 *
 *      Azure Functions isolated worker with ASP.NET Core integration. Triggers stay thin.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.Hosting;

using NashaApi;
using NashaLib;

namespace NashaFn;

internal static class Program
{
    private static void Main(string[] args)
    {
        var builder = FunctionsApplication.CreateBuilder(args);
        builder.ConfigureFunctionsWebApplication();
        builder.UseMiddleware<UnhandledFailureMiddleware>();

        builder.Services.AddNashaApi(builder.Configuration, ServiceIdentity.FromAssembly(typeof(Program).Assembly));

        builder.Build().Run();
    }
}
