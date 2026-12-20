using System;
namespace ForesTycoon.Editor;
internal sealed record RuleObjectBrowserContext(RuleBookEditor Book, RuleWorkspaceUiState State, Action<int> OpenRule,
    Action RefreshCatalog, Func<string> LiveStatus, Action<string> SetMessage);
