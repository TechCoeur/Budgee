using System.Runtime.ExceptionServices;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Budgee.Tests;

// RunAsync disposes a failed app before DeferredHost.StartAsync can observe its exception.
// Recover only the actual startup validation failure logged by the host, never accept disposal alone.
public sealed class StartupValidationFactory(bool waitForFailedHostDisposal = false) : WebApplicationFactory<Program>
{
    private const string HostCategory = "Microsoft.Extensions.Hosting.Internal.Host";
    private readonly TaskCompletionSource<OptionsValidationException> validationFailure = new(TaskCreationOptions.RunContinuationsAsynchronously);

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.ConfigureLogging(logging =>
    {
        logging.AddProvider(new StartupFailureProvider(validationFailure));
        logging.AddFilter<StartupFailureProvider>(HostCategory, LogLevel.Error);
    });

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = builder.Build();
        try
        {
            if (waitForFailedHostDisposal)
            {
                // Force the CI failure ordering in the regression test without timing-based sleeps.
                validationFailure.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                var disposed = SpinWait.SpinUntil(() =>
                {
                    try { host.Services.GetRequiredService<IHostApplicationLifetime>(); return false; }
                    catch (ObjectDisposedException e) when (e.ObjectName == nameof(IServiceProvider)) { return true; }
                }, TimeSpan.FromSeconds(10));
                if (!disposed) throw new TimeoutException("Failed application host was not disposed.");
            }
            host.Start();
            return host;
        }
        catch (ObjectDisposedException e) when (e.ObjectName == nameof(IServiceProvider) && validationFailure.Task.IsCompletedSuccessfully)
        {
            ExceptionDispatchInfo.Capture(validationFailure.Task.Result).Throw();
            throw;
        }
        finally
        {
            // WebApplicationFactory cannot retain/dispose a host when CreateHost throws.
            if (validationFailure.Task.IsCompletedSuccessfully) host.Dispose();
        }
    }

    private sealed class StartupFailureProvider(TaskCompletionSource<OptionsValidationException> failure) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new StartupFailureLogger(categoryName, failure);
        public void Dispose() { }
    }
    private sealed class StartupFailureLogger(string category, TaskCompletionSource<OptionsValidationException> failure) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => category == HostCategory && logLevel >= LogLevel.Error;
        public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(level) && exception is OptionsValidationException validation) failure.TrySetResult(validation);
        }
    }
}
