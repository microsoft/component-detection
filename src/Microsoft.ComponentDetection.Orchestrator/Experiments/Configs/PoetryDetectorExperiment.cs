namespace Microsoft.ComponentDetection.Orchestrator.Experiments.Configs;

using Microsoft.ComponentDetection.Contracts;
using Microsoft.ComponentDetection.Detectors.Poetry;

/// <summary>
/// Records <see cref="PoetryComponentDetector"/> discoveries against an empty baseline.
/// </summary>
internal sealed class PoetryDetectorExperiment : IExperimentConfiguration
{
    /// <inheritdoc />
    public string Name => nameof(PoetryDetectorExperiment);

    /// <inheritdoc />
    public bool IsInControlGroup(IComponentDetector componentDetector) => false;

    /// <inheritdoc />
    public bool IsInExperimentGroup(IComponentDetector componentDetector) => componentDetector is PoetryComponentDetector;

    /// <inheritdoc />
    public bool ShouldRecord(IComponentDetector componentDetector, int numComponents) => true;
}
