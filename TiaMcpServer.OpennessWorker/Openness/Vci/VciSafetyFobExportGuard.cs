using System.Collections;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.SW.Blocks;
using TiaMcpServer.OpennessWorker.Openness.Infrastructure;

namespace TiaMcpServer.OpennessWorker.Openness.Vci;

internal static class VciSafetyFobExportGuard
{
    private static readonly Lazy<MethodInfo?> SafetyServiceMethod = new(FindSafetyServiceMethod);

    internal static bool ShouldRefuse(VciLeaf leaf, string format) =>
        ShouldRefuse(leaf, format, ReadSafetyAdministration);

    internal static bool ShouldRefuse(
        VciLeaf leaf,
        string format,
        Func<DeviceItem, IEngineeringObject?> readSafetyAdministration
    )
    {
        if (
            !string.Equals(format, "SimaticSD", StringComparison.OrdinalIgnoreCase)
            || leaf.Object is not OB block
            || leaf.PlcDeviceItem is not { } cpu
        )
            return false;

        try
        {
            if (
                block.ProgrammingLanguage.ToString() != "SCL"
                || ReadProperty(block, "SecondaryType") is not "CyclicInterrupt.Safety"
            )
                return false;

            var safety = readSafetyAdministration(cpu);
            if (
                safety is null
                || !object.Equals(safety.Parent, cpu)
                || ReadProperty(safety, "RuntimeGroups") is not IEnumerable runtimeGroups
            )
                return false;

            // Same names can occur on different CPUs. Match only the group associated with the selected OB's CPU,
            // and require both native selectors to agree. A case-only match or duplicate is inconclusive.
            var name = block.Name;
            IEngineeringObject? match = null;
            foreach (var item in runtimeGroups)
            {
                if (item is not IEngineeringObject group)
                    return false;
                if (
                    ReadProperty(group, "FOBName") is not string fobName
                    || !string.Equals(name, fobName, StringComparison.OrdinalIgnoreCase)
                )
                    continue;
                if (match is not null || !string.Equals(name, fobName, StringComparison.Ordinal))
                    return false;
                match = group;
            }

            return match?.GetAttribute("FOBNumber") is int number && number == block.Number;
        }
        catch (EngineeringException ex) when (OpennessExceptions.IsRecoverablePropertyFailure(ex))
        {
            // Unsupported optional properties cannot establish the positive hazard predicate.
            return false;
        }
    }

    private static IEngineeringObject? ReadSafetyAdministration(DeviceItem cpu) =>
        InvokeNative(() => SafetyServiceMethod.Value?.Invoke(cpu, null)) as IEngineeringObject;

    private static MethodInfo? FindSafetyServiceMethod()
    {
        // Use the installed Safety module matching the already-loaded Openness API. It is optional on installations
        // without Safety, and no compile-time reference is needed for ordinary VCI operations.
        var baseAssembly = typeof(DeviceItem).Assembly;
        var directory = Path.GetDirectoryName(baseAssembly.Location);
        if (string.IsNullOrEmpty(directory))
            return null;

        var expected = new AssemblyName(baseAssembly.FullName!)
        {
            Name = "Siemens.Engineering.Safety",
        };
        Type? service;
        try
        {
            var safetyAssembly = Assembly.LoadFrom(
                Path.Combine(directory, "Siemens.Engineering.Safety.dll")
            );
            if (
                !string.Equals(safetyAssembly.FullName, expected.FullName, StringComparison.Ordinal)
            )
                return null;
            service = safetyAssembly.GetType(
                "Siemens.Engineering.Safety.SafetyAdministration",
                throwOnError: false
            );
        }
        catch (Exception ex)
            when (ex
                    is FileNotFoundException
                        or FileLoadException
                        or BadImageFormatException
                        or TypeLoadException
            )
        {
            return null;
        }
        if (service is null)
            return null;

        return typeof(DeviceItem)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Single(method =>
                method.Name == "GetService"
                && method.IsGenericMethodDefinition
                && method.GetGenericArguments().Length == 1
                && method.GetParameters().Length == 0
            )
            .MakeGenericMethod(service);
    }

    private static object? ReadProperty(object instance, string name) =>
        InvokeNative(() => instance.GetType().GetProperty(name)?.GetValue(instance));

    private static object? InvokeNative(Func<object?> call)
    {
        try
        {
            return call();
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }
}
