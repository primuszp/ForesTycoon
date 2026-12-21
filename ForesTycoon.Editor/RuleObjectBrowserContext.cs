using System;
namespace ForesTycoon.Editor;
internal sealed record RuleObjectBrowserContext(RuleBookEditor Book, RuleWorkspaceUiState State, Action<int> OpenRule,
    Func<ForesTycoon.Editor.Core.RuleUsage> Usage, Action<string> OpenUser,
    Action RefreshCatalog, Func<string> LiveStatus, Action<string> SetMessage);
