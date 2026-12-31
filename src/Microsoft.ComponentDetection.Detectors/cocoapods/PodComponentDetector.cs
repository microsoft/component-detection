#nullable disable
namespace Microsoft.ComponentDetection.Detectors.CocoaPods;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.ComponentDetection.Common;
using Microsoft.ComponentDetection.Contracts;
using Microsoft.ComponentDetection.Contracts.Internal;
using Microsoft.ComponentDetection.Contracts.TypedComponent;
using Microsoft.Extensions.Logging;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;

public class PodComponentDetector : FileComponentDetector
{
    public PodComponentDetector(
        IComponentStreamEnumerableFactory componentStreamEnumerableFactory,
        IObservableDirectoryWalkerFactory walkerFactory,
        ILogger<PodComponentDetector> logger)
    {
        this.ComponentStreamEnumerableFactory = componentStreamEnumerableFactory;
        this.Scanner = walkerFactory;
        this.Logger = logger;
    }

    public override string Id { get; } = "CocoaPods";

    public override IEnumerable<string> Categories => [Enum.GetName(typeof(DetectorClass), DetectorClass.CocoaPods)];

    public override IList<string> SearchPatterns { get; } = ["Podfile.lock"];

    public override IEnumerable<ComponentType> SupportedComponentTypes { get; } = [ComponentType.Pod, ComponentType.Git];

    public override int Version { get; } = 2;

    protected override async Task OnFileFoundAsync(ProcessRequest processRequest, IDictionary<string, string> detectorArgs, CancellationToken cancellationToken = default)
    {
        var singleFileComponentRecorder = processRequest.SingleFileComponentRecorder;
        var file = processRequest.ComponentStream;

        this.Logger.LogDebug("Found {Pattern}: {Location}", file.Pattern, file.Location);

        try
        {
            var podfileLock = await ParsePodfileLockAsync(file, cancellationToken);

            this.ProcessPodfileLock(singleFileComponentRecorder, podfileLock, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            this.Logger.LogError(e, "Error parsing Podfile.lock at {Location}", file.Location);
        }
    }

    private static async Task<PodfileLock> ParsePodfileLockAsync(IComponentStream file, CancellationToken cancellationToken)
    {
        var fileContent = await new StreamReader(file.Stream).ReadToEndAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var input = new StringReader(fileContent);
        var deserializer = new DeserializerBuilder()
            .IgnoreUnmatchedProperties()
            .Build();

        return deserializer.Deserialize<PodfileLock>(input);
    }

    private static (Pod Pod, string Key, DetectedComponent DetectedComponent)[] ReadPodfileLock(PodfileLock podfileLock, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return podfileLock.Pods.Select(pod =>
            {
                // Find the spec repository URL for this pod
                var specRepository = podfileLock.GetSpecRepositoryOfSpec(pod.Podspec) ?? string.Empty;

                // Check if the Podspec comes from a git repository or not
                TypedComponent typedComponent;
                string key;
                if (podfileLock.CheckoutOptions.TryGetValue(pod.Podspec, out var checkoutOptions)
                    && checkoutOptions.TryGetValue(":git", out var gitOption)
                    && checkoutOptions.TryGetValue(":commit", out var commitOption))
                {
                    // Create the Git component
                    gitOption = NormalizePodfileGitUri(gitOption);
                    typedComponent = new GitComponent(new Uri(gitOption), commitOption);
                    key = $"{commitOption}@{gitOption}";
                }
                else
                {
                    // Create the Pod component
                    typedComponent = new PodComponent(pod.Podspec, pod.Version, specRepository);
                    key = $"{pod.Podspec}:{pod.Version}@{specRepository}";
                }

                var detectedComponent = new DetectedComponent(typedComponent);

                return (pod, key, detectedComponent);
            })
            .ToArray();
    }

    private static string NormalizePodfileGitUri(string gitOption)
    {
        // Podfiles can be built using git@ references to .git files, but this is not a valid Uri
        // schema. Normalize to https:// so Uri creation doesn't fail
        if (gitOption.StartsWith("git@", StringComparison.OrdinalIgnoreCase))
        {
            return $"https://{gitOption[4..]}";
        }

        return gitOption;
    }

    private void ProcessPodfileLock(
        ISingleFileComponentRecorder singleFileComponentRecorder,
        PodfileLock podfileLock,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (podfileLock.Pods.Count == 0)
        {
            return;
        }

        // Create a set of root podspecs
        var rootPodspecs = new HashSet<string>(podfileLock.Dependencies.Select(p => p.Podspec));

        var podKeyDetectedComponents = ReadPodfileLock(podfileLock, cancellationToken);
        var rootComponents = new Dictionary<string, DetectedComponent>();
        var nonRootComponents = new Dictionary<string, DetectedComponent>();

        foreach (var (pod, key, detectedComponent) in podKeyDetectedComponents)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Check if the pod is a root component and add it to the list of discovered components
            if (rootPodspecs.Contains(pod.Podspec))
            {
                if (nonRootComponents.TryGetValue(key, out var existingComponent))
                {
                    rootComponents.TryAdd(key, existingComponent);
                    nonRootComponents.Remove(key);
                }
                else
                {
                    rootComponents.TryAdd(key, detectedComponent);
                }
            }
            else if (!rootComponents.ContainsKey(key))
            {
                nonRootComponents.TryAdd(key, detectedComponent);
            }
            else
            {
                // Ignore current element, it will be recovered later via a root or non-root!
            }
        }

        var dependenciesMap = new Dictionary<string, HashSet<string>>();

        // Map a pod ID to the list of the pod's dependencies
        var podDependencies = new Dictionary<string, List<PodDependency>>();

        // Map a podspec to the pod ID
        var podSpecs = new Dictionary<string, string>();

        foreach (var pod in podfileLock.Pods)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Find the spec repository URL for this pod
            var specRepository = podfileLock.GetSpecRepositoryOfSpec(pod.Podspec) ?? string.Empty;

            // Check if the Podspec comes from a git repository or not
            TypedComponent typedComponent;
            string key;
            if (podfileLock.CheckoutOptions.TryGetValue(pod.Podspec, out var checkoutOptions)
                && checkoutOptions.TryGetValue(":git", out var gitOption)
                && checkoutOptions.TryGetValue(":commit", out var commitOption))
            {
                // Create the Git component
                gitOption = NormalizePodfileGitUri(gitOption);
                typedComponent = new GitComponent(new Uri(gitOption), commitOption);
                key = $"{commitOption}@{gitOption}";
            }
            else
            {
                // Create the Pod component
                typedComponent = new PodComponent(pod.Podspec, pod.Version, specRepository);
                key = $"{pod.Podspec}:{pod.Version}@{specRepository}";
            }

            var detectedComponent = new DetectedComponent(typedComponent)
            {
                DependencyRoots = new HashSet<TypedComponent>(new ComponentComparer()),
            };

            // Check if the pod is a root component and add it to the list of discovered components
            if (rootPodspecs.Contains(pod.Podspec))
            {
                if (nonRootComponents.TryGetValue(key, out var existingComponent))
                {
                    rootComponents.TryAdd(key, existingComponent);
                    nonRootComponents.Remove(key);
                }
                else
                {
                    rootComponents.TryAdd(key, detectedComponent);
                }
            }
            else if (!rootComponents.ContainsKey(key))
            {
                nonRootComponents.TryAdd(key, detectedComponent);
            }

            // Update the podspec map
            podSpecs.TryAdd(pod.Podspec, key);

            // Update the pod dependencies map
            if (podDependencies.TryGetValue(key, out var dependencies))
            {
                dependencies.AddRange(pod.Dependencies);
            }
            else
            {
                podDependencies.TryAdd(key, new List<PodDependency>(pod.Dependencies));
            }
        }

        foreach (var pod in podDependencies)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Add all the dependencies to the map, without duplicates
            dependenciesMap.TryAdd(pod.Key, []);

            foreach (var dependency in pod.Value)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (podSpecs.TryGetValue(dependency.Podspec, out var dependencyKey))
                {
                    if (dependencyKey != pod.Key)
                    {
                        var temp = podSpecs[dependency.Podspec];
                        dependenciesMap[pod.Key].Add(podSpecs[dependency.Podspec]);
                    }
                }
                else
                {
                    this.Logger.LogWarning("Missing podspec declaration. podspec={Podspec}, version={PodVersion}", dependency.Podspec, dependency.PodVersion);
                    singleFileComponentRecorder.RegisterPackageParseFailure($"{dependency.Podspec} - {dependency.PodVersion}");
                }
            }
        }

        foreach (var rootComponent in rootComponents)
        {
            cancellationToken.ThrowIfCancellationRequested();

            singleFileComponentRecorder.RegisterUsage(
                rootComponent.Value,
                isExplicitReferencedDependency: true);

            if (!dependenciesMap.TryGetValue(rootComponent.Key, out var directDependencies) || directDependencies.Count == 0)
            {
                continue;
            }

            // Track visits per root so shared dependencies remain attributed to every root.
            var visited = new HashSet<string>(directDependencies, StringComparer.Ordinal) { rootComponent.Key };
            var dependencies = new Queue<string>(directDependencies);
            while (dependencies.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var dependency = dependencies.Dequeue();

                if (rootComponents.TryGetValue(dependency, out var detectedRootComponent))
                {
                    // Found another root component
                    singleFileComponentRecorder.RegisterUsage(
                        detectedRootComponent,
                        isExplicitReferencedDependency: true,
                        parentComponentId: rootComponent.Value.Component.Id);
                }
                else if (nonRootComponents.TryGetValue(dependency, out var detectedComponent))
                {
                    singleFileComponentRecorder.RegisterUsage(
                        detectedComponent,
                        isExplicitReferencedDependency: true,
                        parentComponentId: rootComponent.Value.Component.Id);

                    if (dependenciesMap.TryGetValue(dependency, out var newDependencies))
                    {
                        foreach (var child in newDependencies)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            if (visited.Add(child))
                            {
                                dependencies.Enqueue(child);
                            }
                        }
                    }
                    else
                    {
                        // Do nothing: there are no known child dependencies to enqueue.
                    }
                }
                else
                {
                    // Do nothing: this dependency key has no component to register.
                }
            }
        }

        foreach (var component in nonRootComponents)
        {
            cancellationToken.ThrowIfCancellationRequested();

            singleFileComponentRecorder.RegisterUsage(
                component.Value,
                isExplicitReferencedDependency: true);
        }
    }

    private class Pod : IYamlConvertible
    {
        public string Name { get; set; }

        public string Version { get; set; }

        public IList<PodDependency> Dependencies { get; set; }

        public string Podspec => this.Name.Split('/', 2)[0];

        public bool IsSubspec => this.Name != this.Podspec;

        public void Read(IParser parser, Type expectedType, ObjectDeserializer nestedObjectDeserializer)
        {
            var hasDependencies = parser.Accept<MappingStart>(out _);
            if (hasDependencies)
            {
                parser.Consume<MappingStart>();
            }

            var podInfo = parser.Consume<Scalar>();
            var components = podInfo.Value.Split(new char[] { '(', ')' }, StringSplitOptions.RemoveEmptyEntries);
            this.Name = components[0].Trim();
            this.Version = components[1].Trim();

            if (hasDependencies)
            {
                this.Dependencies = (IList<PodDependency>)nestedObjectDeserializer(typeof(IList<PodDependency>));

                parser.Consume<MappingEnd>();
            }
            else
            {
                this.Dependencies = Array.Empty<PodDependency>();
            }
        }

        public void Write(IEmitter emitter, ObjectSerializer nestedObjectSerializer)
        {
            throw new NotImplementedException();
        }
    }

    private class PodDependency : IYamlConvertible
    {
        public string PodName { get; set; }

        public string PodVersion { get; set; }

        public string Podspec => this.PodName.Split('/', 2)[0];

        public bool IsSubspec => this.PodName != this.Podspec;

        public void Read(IParser parser, Type expectedType, ObjectDeserializer nestedObjectDeserializer)
        {
            var scalar = parser.Consume<Scalar>();
            var components = scalar.Value.Split(new char[] { '(', ')' }, StringSplitOptions.RemoveEmptyEntries);
            this.PodName = components[0].Trim();
            this.PodVersion = components.Length > 1 ? components[1].Trim() : null;
        }

        public void Write(IEmitter emitter, ObjectSerializer nestedObjectSerializer)
        {
            throw new NotImplementedException();
        }
    }

    private class PodfileLock
    {
        public PodfileLock()
        {
            this.Dependencies = Array.Empty<PodDependency>();
            this.PodspecRepositories = new Dictionary<string, IList<string>>();
            this.PodspecChecksums = new Dictionary<string, string>();
            this.ExternalSources = new Dictionary<string, IDictionary<string, string>>();
            this.CheckoutOptions = new Dictionary<string, IDictionary<string, string>>();
            this.Pods = Array.Empty<Pod>();
        }

        [YamlMember(Alias = "PODFILE CHECKSUM", ApplyNamingConventions = false)]
        public string Checksum { get; set; }

        [YamlMember(Alias = "COCOAPODS", ApplyNamingConventions = false)]
        public string CocoapodsVersion { get; set; }

        [YamlMember(Alias = "DEPENDENCIES", ApplyNamingConventions = false)]
        public IList<PodDependency> Dependencies { get; set; }

        [YamlMember(Alias = "SPEC REPOS", ApplyNamingConventions = false)]
        public IDictionary<string, IList<string>> PodspecRepositories { get; set; }

        [YamlMember(Alias = "SPEC CHECKSUMS", ApplyNamingConventions = false)]
        public IDictionary<string, string> PodspecChecksums { get; set; }

        [YamlMember(Alias = "EXTERNAL SOURCES", ApplyNamingConventions = false)]
        public IDictionary<string, IDictionary<string, string>> ExternalSources { get; set; }

        [YamlMember(Alias = "CHECKOUT OPTIONS", ApplyNamingConventions = false)]
        public IDictionary<string, IDictionary<string, string>> CheckoutOptions { get; set; }

        [YamlMember(Alias = "PODS", ApplyNamingConventions = false)]
        public IList<Pod> Pods { get; set; }

        public string GetSpecRepositoryOfSpec(string specName)
        {
            foreach (var repository in this.PodspecRepositories)
            {
                if (repository.Value.Contains(specName))
                {
                    // CocoaPods specs are stored in a git repo but depending on settings/CocoaPods version
                    // the repo is shown differently in the Podfile.lock
                    return repository.Key.ToUpperInvariant() switch
                    {
                        "TRUNK" or "https://github.com/cocoapods/specs.git" => "TRUNK",
                        _ => repository.Key,
                    };
                }
            }

            return null;
        }
    }
}
