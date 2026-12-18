/*
 * Module Name
 *
 *      StoreFactAttribute.cs
 *
 * Abstract
 *
 *      [StoreFact] runs a contract fact for each store class, and skips it
 *      (rather than passing it) when the class needs an environment variable
 *      that isn't set, as the live Cosmos facts do. xUnit 2 has no runtime
 *      skip, so this is its documented extension point: a test case discoverer.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace NashaLib.Tests;

[AttributeUsage(AttributeTargets.Method)]
[XunitTestCaseDiscoverer(
    "NashaLib.Tests.StoreFactDiscoverer",
    "NashaLib.Tests"
)]
public sealed class StoreFactAttribute : FactAttribute { }

[AttributeUsage(AttributeTargets.Class)]
public sealed class RequiresEnvironmentVariableAttribute(string name)
    : Attribute
{
    public string Name { get; } = name;

    public static string? SkipReasonFor(ITypeInfo testClass)
    {
        ArgumentNullException.ThrowIfNull(testClass);

        string? name = testClass
            .GetCustomAttributes(typeof(RequiresEnvironmentVariableAttribute))
            .Select(attribute =>
                attribute.GetConstructorArguments().Single() as string
            )
            .FirstOrDefault();
        return
            name is null
            || !string.IsNullOrWhiteSpace(
                Environment.GetEnvironmentVariable(name)
            )
            ? null
            : $"Set {name} to run these facts.";
    }
}

public sealed class StoreFactDiscoverer(IMessageSink diagnosticMessageSink)
    : IXunitTestCaseDiscoverer
{
    public IEnumerable<IXunitTestCase> Discover(
        ITestFrameworkDiscoveryOptions discoveryOptions,
        ITestMethod testMethod,
        IAttributeInfo factAttribute
    )
    {
        ArgumentNullException.ThrowIfNull(discoveryOptions);

        yield return new StoreTestCase(
            diagnosticMessageSink,
            discoveryOptions.MethodDisplayOrDefault(),
            discoveryOptions.MethodDisplayOptionsOrDefault(),
            testMethod
        );
    }
}

public sealed class StoreTestCase : XunitTestCase
{
    [Obsolete(
        "Called by the de-serializer; should only be called by deriving classes for de-serialization purposes"
    )]
    public StoreTestCase() { }

    public StoreTestCase(
        IMessageSink diagnosticMessageSink,
        TestMethodDisplay defaultMethodDisplay,
        TestMethodDisplayOptions defaultMethodDisplayOptions,
        ITestMethod testMethod
    )
        : base(
            diagnosticMessageSink,
            defaultMethodDisplay,
            defaultMethodDisplayOptions,
            testMethod
        ) { }

    protected override string GetSkipReason(IAttributeInfo factAttribute) =>
        RequiresEnvironmentVariableAttribute.SkipReasonFor(
            TestMethod.TestClass.Class
        ) ?? base.GetSkipReason(factAttribute);
}
