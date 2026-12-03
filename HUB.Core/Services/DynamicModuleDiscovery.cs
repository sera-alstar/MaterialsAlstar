using System.Reflection;
using HUB.Core.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HUB.Core.Services;

public class ModuleRegistry : IModuleRegistry
{
    private readonly List<IHUBModule> _modules = new();
    private readonly Dictionary<string, bool> _enabledStates = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<IHUBModule> Modules => _modules;

    public void RegisterModule(IHUBModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (_modules.Any(m => string.Equals(m.ModuleId, module.ModuleId, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        _modules.Add(module);
        _enabledStates.TryAdd(module.ModuleId, true);
    }

    public IHUBModule? GetModule(string moduleId)
        => _modules.FirstOrDefault(m => string.Equals(m.ModuleId, moduleId, StringComparison.OrdinalIgnoreCase));

    public bool IsModuleEnabled(string moduleId)
        => !_enabledStates.TryGetValue(moduleId, out var enabled) || enabled;

    public void SetModuleEnabled(string moduleId, bool isEnabled)
        => _enabledStates[moduleId] = isEnabled;
}

public static class DynamicModuleDiscovery
{
    /// <summary>
    /// Scans loaded assemblies and HUB.Modules.*.dll files in <see cref="AppContext.BaseDirectory"/>,
    /// instantiates all <see cref="IHUBModule"/> implementations, registers MVC Application Parts,
    /// and invokes <see cref="IHUBModule.ConfigureServices"/>.
    /// </summary>
    public static IModuleRegistry DiscoverAndRegisterModules(
        this IMvcBuilder mvcBuilder,
        IServiceCollection services,
        IConfiguration configuration)
    {
        var registry = new ModuleRegistry();
        var candidateAssemblies = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);

        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!asm.IsDynamic && !string.IsNullOrWhiteSpace(asm.FullName))
            {
                var simpleName = asm.GetName().Name ?? asm.FullName;
                if (simpleName.StartsWith("HUB.Modules.", StringComparison.OrdinalIgnoreCase))
                {
                    candidateAssemblies.TryAdd(simpleName, asm);
                }
            }
        }

        var baseDir = AppContext.BaseDirectory;
        if (Directory.Exists(baseDir))
        {
            foreach (var dllPath in Directory.EnumerateFiles(baseDir, "HUB.Modules.*.dll", SearchOption.TopDirectoryOnly))
            {
                var asmName = Path.GetFileNameWithoutExtension(dllPath);
                if (!candidateAssemblies.ContainsKey(asmName))
                {
                    try
                    {
                        var loaded = Assembly.LoadFrom(dllPath);
                        candidateAssemblies.TryAdd(asmName, loaded);
                    }
                    catch
                    {
                        // Skip non-loadable binaries
                    }
                }
            }
        }

        foreach (var assembly in candidateAssemblies.Values)
        {
            mvcBuilder.AddApplicationPart(assembly);

            Type[] exportedTypes;
            try
            {
                exportedTypes = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                exportedTypes = ex.Types.Where(t => t != null).Cast<Type>().ToArray();
            }

            foreach (var type in exportedTypes)
            {
                if (type is { IsClass: true, IsAbstract: false } &&
                    typeof(IHUBModule).IsAssignableFrom(type) &&
                    type.GetConstructor(Type.EmptyTypes) != null)
                {
                    if (Activator.CreateInstance(type) is IHUBModule moduleInstance)
                    {
                        registry.RegisterModule(moduleInstance);
                        moduleInstance.ConfigureServices(services, configuration);
                    }
                }
            }
        }

        services.AddSingleton<IModuleRegistry>(registry);
        return registry;
    }

    public static void MapDiscoveredModules(this IEndpointRouteBuilder endpoints)
    {
        var registry = endpoints.ServiceProvider.GetService<IModuleRegistry>();
        if (registry == null) return;

        foreach (var module in registry.Modules)
        {
            if (registry.IsModuleEnabled(module.ModuleId))
            {
                module.ConfigureRouting(endpoints);
            }
        }
    }
}
