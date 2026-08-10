// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Pipelines;

#pragma warning disable ASPIREPROJECTS001 // ProjectLaunchDefaultsAnnotation is experimental.
#pragma warning disable ASPIREPIPELINES001 // Pipeline APIs are experimental.

namespace Aspire.Hosting.Dotnet;

/// <summary>
/// A resource that represents a specified C# project or file-based app added by path.
/// </summary>
/// <remarks>
/// <para>
/// A <see cref="DotnetProjectResource"/> is added by path and is
/// launched as an executable: <c>dotnet run --project &lt;path&gt;</c> for a project file, or
/// <c>dotnet run --file &lt;path&gt;</c> for a file-based app (a <c>.cs</c> file).
/// </para>
/// <para>
/// Automatic publishing is not supported. Use <c>AddProject&lt;TProject&gt;(...)</c> or
/// <c>AddCSharpApp(...)</c> for standard .NET project publishing, explicitly configure container
/// publishing with <c>PublishAsDockerFile(...)</c>, or exclude an intentionally run-only resource
/// with <c>ExcludeFromManifest()</c>.
/// </para>
/// </remarks>
[Experimental("ASPIREDOTNETPROJECT001", UrlFormat = "https://aka.ms/aspire/diagnostics/{0}")]
[AspireExport(ExposeProperties = true)]
public class DotnetProjectResource : ExecutableResource, IResourceWithServiceDiscovery
{
    private const string PublishManifestStepName = "publish-manifest";

    /// <summary>
    /// Initializes a new instance of the <see cref="DotnetProjectResource"/> class.
    /// </summary>
    /// <param name="name">The name of the resource in the application model.</param>
    /// <param name="workingDirectory">The working directory for the app, typically the directory containing the project or <c>.cs</c> file.</param>
    public DotnetProjectResource(string name, string workingDirectory) : base(name, "dotnet", workingDirectory)
    {
        // Ensure uniform C# project defaults, including the Rebuild command and Kestrel endpoint wiring.
        Annotations.Add(new ProjectLaunchDefaultsAnnotation());

        // PublishAsDockerFile replaces the executable with a container that shares this annotation collection,
        // while ExcludeFromManifest appends the ignore callback. Evaluate the final resource shape so both
        // explicit choices remain valid and only an untransformed DotnetProjectResource fails.
        Annotations.Add(new PipelineStepAnnotation(context =>
        {
            var unsupportedResources = context.PipelineContext.Model.Resources
                .OfType<DotnetProjectResource>()
                .Where(resource => !resource.IsExcludedFromPublish())
                .ToArray();

            if (unsupportedResources.Length == 0 || !ReferenceEquals(context.Resource, unsupportedResources[0]))
            {
                return [];
            }

            return
            [
                new PipelineStep
                {
                    Name = "validate-dotnet-project-publish",
                    Description = "Validates publish support for .NET project resources.",
                    Action = _ => throw new DistributedApplicationException(
                        GetUnsupportedPublishMessage(unsupportedResources.Select(resource => resource.Name).ToArray())),
                    RequiredBySteps =
                    [
                        WellKnownPipelineSteps.PublishPrereq,
                        WellKnownPipelineSteps.DeployPrereq,
                        WellKnownPipelineSteps.Publish,
                        WellKnownPipelineSteps.Deploy,
                        PublishManifestStepName
                    ],
                    Resource = unsupportedResources[0]
                }
            ];
        }));

        // Prevent legacy manifest publishing from falling back to executable.v0, which would serialize
        // `dotnet run` arguments containing machine-local project paths.
        Annotations.Add(new ManifestPublishingCallbackAnnotation(_ =>
            Task.FromException(new DistributedApplicationException(GetUnsupportedPublishMessage(Name)))));
    }

    private static string GetUnsupportedPublishMessage(string resourceName) => GetUnsupportedPublishMessage([resourceName]);

    private static string GetUnsupportedPublishMessage(IReadOnlyList<string> resourceNames)
    {
        var subject = resourceNames.Count == 1
            ? $"Resource '{resourceNames[0]}' is a {nameof(DotnetProjectResource)}."
            : $"Resources {string.Join(", ", resourceNames.Select(name => $"'{name}'"))} are {nameof(DotnetProjectResource)} instances.";
        var publishTarget = resourceNames.Count == 1 ? "this resource" : "these resources";
        var runOnlySubject = resourceNames.Count == 1 ? "it" : "a resource";

        return $"{subject} Automatic project publishing for this experimental resource type is not supported. " +
            $"Use {nameof(ProjectResourceBuilderExtensions.AddProject)}<TProject>(...) for an AppHost project reference or {nameof(ProjectResourceBuilderExtensions.AddCSharpApp)}(...) for a path-based project or file-based app. " +
            $"To publish {publishTarget} using explicit container configuration, call {nameof(ExecutableResourceBuilderExtensions.PublishAsDockerFile)}(...). " +
            $"If {runOnlySubject} is intentionally run-only, call {nameof(ResourceBuilderExtensions.ExcludeFromManifest)}().";
    }
}
