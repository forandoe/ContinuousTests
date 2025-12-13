using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Runtime.Versioning;
using AutoTest.TestRunners.Shared.Plugins;
using AutoTest.TestRunners.Shared.Targeting;

namespace AutoTest.TestRunners.Shared.AssemblyAnalysis
{
    public class SystemReflectionProvider : IReflectionProvider
    {
        private readonly TypeLocatorLoadContext _loadContext;
        private readonly ISystemReflectionProvider_Internal _locator;
        private bool _disposed;

        public SystemReflectionProvider(string assembly)
        {
            try
            {
                var probeDirectories = BuildProbeDirectories(assembly);
                _loadContext = new TypeLocatorLoadContext(probeDirectories);
                _locator = new SystemReflectionProvider_Internal(_loadContext);
                _locator.Load(assembly);
            }
            catch (Exception ex)
            {
                Logging.Logger.Write(ex);
            }
        }

        public string GetName()
        {
            return _locator?.GetName() ?? string.Empty;
        }

        public Version GetTargetFramework()
        {
            var versionText = _locator?.GetTargetFramework();
            if (!string.IsNullOrWhiteSpace(versionText) && Version.TryParse(versionText, out var version))
                return version;
            return new Version();
        }

        public Platform GetPlatform()
        {
            return _locator?.GetPlatform() ?? Platform.Unknown;
        }

        public IEnumerable<TypeName> GetReferences()
        {
            return _locator?.GetReferences() ?? Enumerable.Empty<TypeName>();
        }

        public string GetParentType(string type)
        {
            return _locator?.GetParentType(type);
        }

        public SimpleClass LocateClass(string type)
        {
            return _locator?.LocateClass(type);
        }

        public SimpleMethod LocateMethod(string type)
        {
            return _locator?.LocateMethod(type);
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _loadContext?.Unload();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        private static string[] BuildProbeDirectories(string assembly)
        {
            var directories = new List<string>
            {
                SafeDirectoryName(assembly),
                SafeDirectoryName(Assembly.GetExecutingAssembly().Location),
                AppContext.BaseDirectory
            };

            return directories
                .Where(d => !string.IsNullOrWhiteSpace(d))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static string SafeDirectoryName(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return AppContext.BaseDirectory;

            var directory = Path.GetDirectoryName(path);
            return string.IsNullOrWhiteSpace(directory) ? AppContext.BaseDirectory : directory;
        }
    }

    public interface ISystemReflectionProvider_Internal
    {
        void Load(string assembly);
        string GetName();
        string GetTargetFramework();
        Platform GetPlatform();
        List<TypeName> GetReferences();
        string GetParentType(string type);
        SimpleClass LocateClass(string type);
        SimpleMethod LocateMethod(string type);
    }

    public class SystemReflectionProvider_Internal : ISystemReflectionProvider_Internal
    {
        private readonly TypeLocatorLoadContext _loadContext;
        private Assembly _assembly;

        public SystemReflectionProvider_Internal(TypeLocatorLoadContext loadContext)
        {
            _loadContext = loadContext;
        }

        public void Load(string assembly)
        {
            if (string.IsNullOrWhiteSpace(assembly) || !File.Exists(assembly))
                return;

            try
            {
                var fullPath = Path.GetFullPath(assembly);
                _assembly = _loadContext.LoadAssemblyFromPath(fullPath);
            }
            catch (Exception ex)
            {
                Logging.Logger.Write(ex);
            }
        }

        public string GetName()
        {
            return _assembly?.FullName ?? string.Empty;
        }

        public string GetTargetFramework()
        {
            if (_assembly == null)
                return new Version().ToString();

            try
            {
                var attribute = _assembly.GetCustomAttribute<TargetFrameworkAttribute>();
                var frameworkName = attribute?.FrameworkName;
                if (!string.IsNullOrWhiteSpace(frameworkName))
                {
                    var versionText = frameworkName.Split(new[] { "Version=" }, StringSplitOptions.None).LastOrDefault();
                    if (!string.IsNullOrWhiteSpace(versionText))
                    {
                        versionText = versionText.TrimStart('v', 'V');
                        if (Version.TryParse(versionText, out var parsedVersion))
                            return new Version(parsedVersion.Major, parsedVersion.Minor).ToString();
                    }
                }
            }
            catch
            {
            }

            return Environment.Version.ToString();
        }

        public Platform GetPlatform()
        {
            if (_assembly == null)
                return Platform.Unknown;

            try
            {
                var module = _assembly.ManifestModule;
                module.GetPEKind(out var peKinds, out var machine);

                if ((peKinds & PortableExecutableKinds.Required32Bit) != 0 || machine == ImageFileMachine.I386)
                    return Platform.x86;
                if (machine == ImageFileMachine.AMD64 || machine == ImageFileMachine.IA64)
                    return Platform.AnyCPU;
                if ((peKinds & PortableExecutableKinds.ILOnly) != 0)
                    return Platform.AnyCPU;
            }
            catch
            {
            }

            return Platform.Unknown;
        }

        public List<TypeName> GetReferences()
        {
            if (_assembly == null)
                return new List<TypeName>();

            try
            {
                var references = _assembly.GetReferencedAssemblies();
                var names = new List<TypeName>();
                foreach (var reference in references)
                    names.Add(new TypeName(reference.FullName, reference.Name));
                return names;
            }
            catch
            {
                return new List<TypeName>();
            }
        }

        public string GetParentType(string type)
        {
            var end = type?.LastIndexOf('.') ?? -1;
            if (end == -1 || string.IsNullOrEmpty(type))
                return null;
            return type.Substring(0, end);
        }

        public SimpleClass LocateClass(string type)
        {
            var cls = locate(type);
            if (cls == null)
                return null;
            if (cls.GetType() == typeof(SimpleClass))
                return (SimpleClass)cls;
            return null;
        }

        public SimpleMethod LocateMethod(string type)
        {
            var method = locate(type);
            if (method == null)
                return null;
            if (method.GetType() == typeof(SimpleMethod))
                return (SimpleMethod)method;
            return null;
        }

        private SimpleType locate(string type)
        {
            if (_assembly == null)
                return null;

            foreach (var module in _assembly.GetModules())
            {
                var result = locateSimpleType(module.GetTypes(), type);
                if (result != null)
                    return result;
            }
            return null;
        }

        private SimpleType locateSimpleType(Type[] types, string typeName)
        {
            foreach (var type in types)
            {
                if (type.FullName.Equals(typeName))
                    return getType(type);
                var result = locateSimpleType(type.GetNestedTypes(), typeName);
                if (result != null)
                    return result;
                result = locateSimpleMethod(type.GetMethods(), typeName, type.FullName);
                if (result != null)
                    return result;
            }
            return null;
        }

        private SimpleType getType(Type type)
        {
            return new SimpleClass(
                type.FullName,
                getTypeAttributes(type),
                type.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).Select(x => new SimpleField(
                    type.FullName + "." + x.Name,
                    getAttributes(x.GetCustomAttributes(true)).ToList(),
                    x.FieldType.FullName)).ToList(),
                type.GetMethods().Select(x => new SimpleMethod(
                    type.FullName + "." + x.Name,
                    getAttributes(x.GetCustomAttributes(true)).ToList(),
                    x.IsAbstract, x.ReturnType.ToString())).ToList(),
                    type.IsAbstract);
        }

        private List<string> getTypeAttributes(Type type)
        {
            var attributes = new List<string>();
            attributes.AddRange(getAttributes(type.GetCustomAttributes(true)));
            var baseType = type.BaseType;
            if (baseType != null)
                attributes.AddRange(getTypeAttributes(baseType));
            return attributes;
        }

        private IEnumerable<string> getAttributes(object[] customAttributes)
        {
            var attributes = new List<string>();
            foreach (var attribute in customAttributes)
            {
                var type = attribute.GetType();
                attributes.Add(type.FullName);
                addBaseAttributes(attributes, type);
            }
            return attributes;
        }

        private void addBaseAttributes(List<string> attributes, Type type)
        {
            if (type == null)
                return;
            if (type.BaseType == null)
                return;
            attributes.Add(type.BaseType.FullName);
            addBaseAttributes(attributes, type.BaseType);
        }

        private SimpleType locateSimpleMethod(MethodInfo[] methods, string typeName, string typeFullname)
        {
            foreach (var method in methods)
            {
                var fullName = typeFullname + "." + method.Name;
                if (fullName.Equals(typeName))
                    return new SimpleMethod(fullName, getAttributes(method.GetCustomAttributes(true)).ToList(), method.IsAbstract, method.ReturnType.ToString());
            }
            return null;
        }
    }

    public sealed class TypeLocatorLoadContext : AssemblyLoadContext
    {
        private readonly string[] _probingPaths;

        public TypeLocatorLoadContext(IEnumerable<string> probingPaths)
            : base(isCollectible: true)
        {
            _probingPaths = probingPaths
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        public Assembly LoadAssemblyFromPath(string assemblyPath)
        {
            return LoadFromAssemblyPath(Path.GetFullPath(assemblyPath));
        }

        protected override Assembly Load(AssemblyName assemblyName)
        {
            foreach (var path in _probingPaths)
            {
                var candidate = Path.Combine(path, assemblyName.Name + ".dll");
                if (File.Exists(candidate))
                    return LoadFromAssemblyPath(candidate);
            }

            return null;
        }
    }
}
