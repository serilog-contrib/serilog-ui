using System;
using System.Linq;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog.Ui.Core.Models.Options;
using Serilog.Ui.Web.Extensions;
using Xunit;

namespace Serilog.Ui.Web.Tests.Extensions;

[Trait("Ui-ServiceCollection", "Web")]
public class ServiceCollectionExtensionsTest
{
    [Fact]
    public void AddSerilogUi_registers_providers_options_in_services()
    {
        // Act
        var services = new ServiceCollection();
        services.AddSerilogUi(_ => { });

        // Assert
        var options = services.BuildServiceProvider().GetRequiredService<ProvidersOptions>();
        options.Should().NotBeNull();
    }

    [Fact]
    public void AddSerilogUi_adds_nothing_that_runs_or_stores_keys_in_the_host()
    {
        var services = new ServiceCollection();

        services.AddSerilogUi(_ => { });

        services.Should().NotContain(service => service.ServiceType == typeof(IHostedService));
        services.Select(service => service.ServiceType.FullName)
            .Should().NotContain(name => name!.Contains("DataProtection") || name.Contains("Antiforgery"));
    }

    [Fact]
    public void It_throws_if_AddSerilogUi_is_called_twice()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddSerilogUi(_ => { });
        var act = () => services.AddSerilogUi(_ => { });

        // Assert
        act.Should().ThrowExactly<InvalidOperationException>().WithMessage("AddSerilogUi can be invoked one time per service registration.");
    }
}