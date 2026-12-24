#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using ForesTycoon.Rules;

namespace ForesTycoon.Editor.Core;

internal interface IProjectWorkflowRuntime
{
    RuleProject Normalize(RuleProject project);
    RuleProject PrepareDocument(RuleProject project);
    void ValidatePreview(RuleProject project);
    void ApplyPreview(RuleProject project);
    Action<RuleProject> CaptureSceneValidation();
}

