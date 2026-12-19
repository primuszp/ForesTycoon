#nullable enable

namespace ForesTycoon.TreeModels.Generation.Dendro.Params;

public abstract class AbstractParam
{
    public const int General = -999;

    public string Name     { get; }
    public string Group    { get; }
    public int    Level    { get; }
    public int    Order    { get; }
    public string ShortDesc { get; }
    public string LongDesc  { get; }
    protected AbstractParam(string name, string group, int level, int order,
                             string shortDesc, string longDesc)
    {
        Name      = name;
        Group     = group;
        Level     = level;
        Order     = order;
        ShortDesc = shortDesc;
        LongDesc  = longDesc;
    }

    public abstract void   SetValue(string val);
    public abstract string GetValue();
    public abstract string GetDefaultValue();

    public override string ToString() => GetValue();
}
