#nullable enable
using System.Collections.Generic;
using System;
using System.Linq;
using ForesTycoon.Rules;

namespace ForesTycoon.Editor.Core;

/// <summary>Owns stocks and flows. A bound equation edits the flow's actual rate graph.</summary>
internal sealed class DynamicsEditorState
{
    private readonly EditorBuffer<DynamicsModel> buffer = new(new(),
        model => new RuleProject { Dynamics = model }.ToJson(), json => RuleProject.FromJson(json).Dynamics);
    private string? boundFlow;
    internal DynamicsModel Draft => buffer.Value;
    internal long Version { get; private set; }
    internal IReadOnlyList<DynamicsStock> Stocks => Draft.Stocks;
    internal IReadOnlyList<DynamicsFlow> Flows => Draft.Flows;
    internal System.Collections.Generic.HashSet<string> NamedValues() => DynamicsRuntime.Keys(Draft, SimulationWorld.RuleWorldFields);
    /// <summary>A stock the running world does not know yet reads as its authored initial value.</summary>
    internal double ReadStock(string key, Func<string, double> world, IReadOnlyDictionary<string, double> running)
    {
        if (!key.StartsWith("stock.", StringComparison.Ordinal)) return world(key);
        return running.TryGetValue(key[6..], out double value) ? value : Draft.Stocks.Find(s => s.Id == key[6..])?.Initial ?? 0;
    }
    internal BehaviorEditorState Equation { get; }
    internal string? BoundFlow => boundFlow;
    internal event Action? Changing;
    internal event Action? Replaced;

    private readonly Func<RuleProject> project;
    private readonly Action<string, Action> execute;
    internal DynamicsEditorState(Func<RuleProject>? currentProject = null, Action<string, Action>? execute = null)
    {
        this.execute = execute ?? ((_, change) => change());
        Equation = new(execute);
        project = currentProject ?? (() => new() { Dynamics = Draft });
        buffer.Changing += () => { Version++; Changing?.Invoke(); };
        buffer.Replaced += () => {
            Version++;
            BindFlow(Draft.Flows.Any(f => f.Id == boundFlow) ? boundFlow : Draft.Flows.FirstOrDefault()?.Id);
            Replaced?.Invoke();
        };
        Equation.Changing += buffer.Touch;
        Equation.Replaced += AttachEquation;
    }

    internal DynamicsModel Capture() => buffer.Capture();
    internal void Load(DynamicsModel value) => buffer.Load(value);
    private void Edit(string summary, Action change) => execute(summary, () => { change(); buffer.Touch(); });
    internal void EditStock(DynamicsStock stock, Action<DynamicsStock> change)
    {
        if (!Draft.Stocks.Contains(stock)) throw new InvalidOperationException("A készlet már nem a dokumentum része.");
        Edit("készlet módosítása", () => change(stock));
    }
    internal void EditFlow(DynamicsFlow flow, Action<DynamicsFlow> change)
    {
        if (!Draft.Flows.Contains(flow)) throw new InvalidOperationException("Az áramlás már nem a dokumentum része.");
        Edit("áramlás módosítása", () => change(flow));
    }
    internal string[] StockConsumers(DynamicsStock stock) => AuthoringOperations.StockConsumers(project(), stock.Id);
    internal bool IsStockReferenced(DynamicsStock stock) => StockConsumers(stock).Length != 0;
    internal void DeleteStock(DynamicsStock stock)
    {
        if (!Draft.Stocks.Contains(stock)) throw new InvalidOperationException("A készlet már nem a dokumentum része.");
        if (IsStockReferenced(stock)) throw new InvalidOperationException("A készletre még hivatkozik a projekt.");
        Edit("készlet törlése", () => Draft.Stocks.Remove(stock));
    }

    internal void BindFlow(string? id)
    {
        var flow = Draft.Flows.Find(f => f.Id == id);
        boundFlow = flow?.Id;
        if (flow == null) { Equation.LoadDraft(new()); return; }
        Equation.Configure(new[] { DynamicsRuntime.FlowHook(flow) }, DynamicsRuntime.Keys(Draft, SimulationWorld.RuleWorldFields), _ => 0);
        Equation.LoadDraft(new BehaviorModel { Graphs = new() { flow.Rate } });
    }

    private void AttachEquation()
    {
        var flow = Draft.Flows.Find(f => f.Id == boundFlow);
        var graph = Equation.Draft.Graphs.FirstOrDefault();
        if (flow != null && graph != null) flow.Rate = graph;
    }

    internal string CreateStock()
    {
        var stock = new DynamicsStock { Id = "s" + Guid.NewGuid().ToString("N")[..8] };
        Edit("készlet létrehozása", () => Draft.Stocks.Add(stock)); return stock.Id;
    }

    internal string CreateFlow(string? targetStock)
    {
        if (Draft.Stocks.Count == 0) throw new InvalidOperationException("Az áramláshoz előbb készletet hozz létre.");
        string id = "f" + Guid.NewGuid().ToString("N")[..8];
        var flow = new DynamicsFlow { Id = id, To = Draft.Stocks.Any(s => s.Id == targetStock) ? targetStock! : Draft.Stocks[0].Id,
            Rate = new BehaviorGraph { Id = "rate." + id, Name = "Áramlási ráta", Hook = "flow." + id, Kind = "dynamics", Output = "rate",
                Nodes = new() { new() { Id = "rate", Name = "Ráta", Operation = BehaviorOperation.Constant, Value = 1, X = 40, Y = 60 } } } };
        Edit("áramlás létrehozása", () => Draft.Flows.Add(flow)); BindFlow(id); return id;
    }

    internal void DeleteFlow(string id)
    {
        if (!Draft.Flows.Any(f => f.Id == id)) return;
        Edit("áramlás törlése", () => Draft.Flows.RemoveAll(f => f.Id == id));
        if (boundFlow == id) BindFlow(null);
    }
}
