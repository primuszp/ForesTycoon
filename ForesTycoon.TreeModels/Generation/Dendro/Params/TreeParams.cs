#nullable enable
using System;
using System.IO;
using System.Collections.Generic;

using System.Xml.Linq;

namespace ForesTycoon.TreeModels.Generation.Dendro.Params;

/// <summary>
/// All tree generation parameters. Port of Java Params class.
/// </summary>
public class TreeParams
{
    // Tree shape constants
    public const int Conical           = 0;
    public const int Spherical         = 1;
    public const int Hemispherical     = 2;
    public const int Cylindrical       = 3;
    public const int TaperedCylindrical= 4;
    public const int Flame             = 5;
    public const int InverseConical    = 6;
    public const int TendFlame         = 7;
    public const int Envelope          = 8;

    public readonly LevelParams[] LevelParamsArr = new LevelParams[4];
    public readonly Dictionary<string, AbstractParam> ParamDb = new(StringComparer.Ordinal);

    // Derived / prepared values
    public double ScaleTree;

    // General params (populated by Prepare)
    public double LeafQuality;
    public int    Levels;
    public double Ratio;
    public double RatioPower;
    public int    Shape;
    public double BaseSize;
    public double Flare;
    public int    Leaves;
    public int    LeafDistrib;
    public double Scale;
    public double ScaleV;
    public double Scale0;
    public double AttractionUp;
    public double PruneRatio;
    public double PrunePowerLow;
    public double PrunePowerHigh;
    public double PruneWidth;
    public double PruneWidthPeak;
    public int    BaseSplits0;

    public double LeavesErrorValue;

    public TreeParams()
    {
        for (int l = 0; l < 4; l++)
            LevelParamsArr[l] = new LevelParams(l, ParamDb);
        RegisterParams();
    }

    public LevelParams GetLevelParams(int stemLevel) =>
        LevelParamsArr[Math.Min(stemLevel, 3)];

    public void SetParam(string name, string value)
    {
        if (!ParamDb.TryGetValue(name, out var p))
            throw new ParamException($"Unknown parameter {name}!");
        p.SetValue(value);
    }

    public void Prepare(int seed)
    {
        FromDb();
        ParameterLimits.ValidateForGeneration(ParamDb);

        for (int l = 0; l < Math.Min(Levels, 4); l++)
        {
            var lp = LevelParamsArr[l];
            if (lp.NSegSplits > 0 && lp.NSplitAngle == 0)
                throw new ParamException("nSplitAngle may not be 0.");
        }

        long rnd = LevelParamsArr[0].InitRandom(seed);
        for (int i = 1; i < 4; i++)
            rnd = LevelParamsArr[i].InitRandom(rnd);

        ScaleTree = Scale + LevelParamsArr[0].Var(ScaleV);
        if (ScaleTree <= 0)
            throw new ParamException("Scale and ScaleV produced a non-positive tree scale for this seed.");
    }

    public double GetShapeRatio(double ratio) => GetShapeRatio(ratio, Shape);

    public double GetShapeRatio(double ratio, int shape) => shape switch
    {
        Conical            => ratio,
        Spherical          => 0.2 + 0.8 * Math.Sin(Math.PI * ratio),
        Hemispherical      => 0.2 + 0.8 * Math.Sin(0.5 * Math.PI * ratio),
        Cylindrical        => 1.0,
        TaperedCylindrical => 0.5 + 0.5 * ratio,
        Flame              => ratio <= 0.7 ? ratio / 0.7 : (1 - ratio) / 0.3,
        InverseConical     => 1 - 0.8 * ratio,
        TendFlame          => ratio <= 0.7 ? 0.5 + 0.5 * ratio / 0.7 : 0.5 + 0.5 * (1 - ratio) / 0.3,
        Envelope           => ratio < 0 || ratio > 1 ? 0
                              : ratio < (1 - PruneWidthPeak)
                                  ? Math.Pow(ratio / (1 - PruneWidthPeak), PrunePowerHigh)
                                  : Math.Pow((1 - ratio) / (1 - PruneWidthPeak), PrunePowerLow),
        _                  => 0
    };

    private void FromDb()
    {
        LeafQuality    = GetDbl("LeafQuality");
        Levels         = GetInt("Levels");
        Ratio          = GetDbl("Ratio");
        RatioPower     = GetDbl("RatioPower");
        Shape          = GetInt("Shape");
        BaseSize       = GetDbl("BaseSize");
        Flare          = GetDbl("Flare");
        Leaves         = GetInt("Leaves");
        LeafDistrib    = GetInt("LeafDistrib");
        Scale          = GetDbl("Scale");
        ScaleV         = GetDbl("ScaleV");
        Scale0         = GetDbl("0Scale");
        AttractionUp   = GetDbl("AttractionUp");
        PruneRatio     = GetDbl("PruneRatio");
        PrunePowerLow  = GetDbl("PrunePowerLow");
        PrunePowerHigh = GetDbl("PrunePowerHigh");
        PruneWidth     = GetDbl("PruneWidth");
        PruneWidthPeak = GetDbl("PruneWidthPeak");
        BaseSplits0    = GetInt("0BaseSplits");

        for (int i = 0; i <= Math.Min(Levels, 3); i++)
            LevelParamsArr[i].FromDb(i == Levels);
    }

    private int    GetInt(string n) => ((IntParam)ParamDb[n]).IntValue();
    private double GetDbl(string n) => ((FloatParam)ParamDb[n]).DoubleValue();

    // -----------------------------------------------------------------------
    // XML I/O
    // -----------------------------------------------------------------------

    public void ReadFromXml(Stream stream)
    {
        var doc = XDocument.Load(stream);
        foreach (var el in doc.Descendants())
        {
            if (el.Name == "species")
                SetParam("Species", el.Attribute("name")?.Value ?? "default");
            else if (el.Name == "param")
            {
                string? name  = el.Attribute("name")?.Value;
                string? value = el.Attribute("value")?.Value;
                if (name != null && value != null)
                {
                    try { SetParam(name, value); }
                    catch (ParamException ex)
                    { Console.Error.WriteLine(ex.Message); }
                }
            }
        }
    }

    // -----------------------------------------------------------------------
    // Parameter registration (mirrors Java Params.registerParams)
    // -----------------------------------------------------------------------

    private int _order;

    private void RegisterParams()
    {
        _order = 1;

        Str("Species", "default", "SHAPE", "the tree's species", "");
        Int("Shape", 0, 8, 0, "SHAPE", "general tree shape id", "");
        Int("Levels", 0, 9, 3, "SHAPE", "levels of recursion", "");
        Dbl("Scale", 1e-6, double.PositiveInfinity, 10, "SHAPE", "average tree size in meters", "");
        Dbl("ScaleV", 0, double.PositiveInfinity, 0, "SHAPE", "variation of tree size", "");
        Dbl("BaseSize", 0, 1, 0.25, "SHAPE", "fractional branchless area", "");
        Int("0BaseSplits", 0, int.MaxValue, 0, "SHAPE", "stem splits at base", "");
        Dbl("Ratio", 1e-6, double.PositiveInfinity, 0.05, "TRUNK", "trunk radius/length ratio", "");
        Dbl("RatioPower", double.NegativeInfinity, double.PositiveInfinity, 1.0, "SHAPE", "radius reduction", "");
        Dbl("Flare", -1, double.PositiveInfinity, 0.5, "TRUNK", "expansion at base", "");
        Int("Lobes", 0, int.MaxValue, 0, "TRUNK", "sinusoidal cross-section variation", "");
        Dbl("LobeDepth", 0, double.PositiveInfinity, 0, "TRUNK", "amplitude of cross-section variation", "");
        Int("Leaves", int.MinValue, int.MaxValue, 0, "LEAVES", "number of leaves per stem", "");
        Str("LeafShape", "0", "LEAVES", "leaf shape id", "");
        Dbl("LeafScale", 1e-6, double.PositiveInfinity, 0.2, "LEAVES", "leaf length", "");
        Dbl("LeafScaleX", 1e-6, double.PositiveInfinity, 0.5, "LEAVES", "fractional leaf width", "");
        Dbl("LeafBend", 0, 1, 0.3, "LEAVES", "leaf orientation toward light", "");
        Dbl("LeafStemLen", double.NegativeInfinity, double.PositiveInfinity, 0.5, "LEAVES", "fractional leaf stem length", "");
        Int("LeafDistrib", 0, 8, 4, "LEAVES", "leaf distribution", "");
        Dbl("LeafQuality", 1e-6, 1.0, 1.0, "QUALITY", "leaf quality/count reduction", "");
        Dbl("Smooth", 0, 1, 0.5, "QUALITY", "smooth value", "");
        Dbl("AttractionUp", double.NegativeInfinity, double.PositiveInfinity, 0, "SHAPE", "upward/downward tendency", "");
        Dbl("PruneRatio", 0, 1, 0, "PRUNING", "fractional effect of pruning", "");
        Dbl("PruneWidth", 0, 1, 0.5, "PRUNING", "width of envelope peak", "");
        Dbl("PruneWidthPeak", 0, 1, 0.5, "PRUNING", "position of envelope peak", "");
        Dbl("PrunePowerLow", 0, double.PositiveInfinity, 0.5, "PRUNING", "curvature below peak", "");
        Dbl("PrunePowerHigh", 0, double.PositiveInfinity, 0.5, "PRUNING", "curvature above peak", "");
        Dbl("0Scale", 1e-6, double.PositiveInfinity, 1.0, "TRUNK", "extra trunk scaling", "");
        Dbl("0ScaleV", 0, double.PositiveInfinity, 0, "TRUNK", "variation for extra trunk scaling", "");

        Dbl4("nLength",     0+1e-7, double.PositiveInfinity, 1,0.5,0.5,0.5,     "LENTAPER","fractional length","");
        Dbl4("nLengthV",    0, double.PositiveInfinity,      0,0,0,0,            "LENTAPER","length variation","");
        Dbl4("nTaper",      0, 2.99999999,                   1,1,1,1,            "LENTAPER","cross-section scaling","");
        Dbl4("nSegSplits",  0, double.PositiveInfinity,      0,0,0,0,            "SPLITTING","splits per segment","");
        Dbl4("nSplitAngle", 0, 180,                          0,0,0,0,            "SPLITTING","splitting angle","");
        Dbl4("nSplitAngleV",0, 180,                          0,0,0,0,            "SPLITTING","splitting angle variation","");
        Int4("nCurveRes",   1, int.MaxValue,                 3,3,1,1,            "CURVATURE","curvature resolution","");
        Dbl4("nCurve",      double.NegativeInfinity,double.PositiveInfinity, 0,0,0,0, "CURVATURE","curving angle","");
        Dbl4("nCurveV",     -90, double.PositiveInfinity,    0,0,0,0,            "CURVATURE","curving angle variation","");
        Dbl4("nCurveBack",  double.NegativeInfinity,double.PositiveInfinity, 0,0,0,0, "CURVATURE","curving angle upper half","");
        Dbl4("nDownAngle",  -179.9999999,179.999999,         0,30,30,30,         "BRANCHING","angle from parent","");
        Dbl4("nDownAngleV", -179.9999999,179.9999999,        0,0,0,0,            "BRANCHING","down angle variation","");
        Dbl4("nRotate",     -360,360,                        0,120,120,120,      "BRANCHING","spiraling angle","");
        Dbl4("nRotateV",    -360,360,                        0,0,0,0,            "BRANCHING","spiraling angle variation","");
        Int4("nBranches",   0, int.MaxValue,                 1,10,5,5,           "BRANCHING","number of branches","");
        Dbl4("nBranchDist", 0, 1,                            0,1,1,1,            "BRANCHING","branch distribution","");
    }

    private void Int(string name, int min, int max, int def, string grp, string sd, string ld)
    {
        ParamDb[name] = new IntParam(name, min, max, def, grp, AbstractParam.General, _order++, sd, ld);
    }
    private void Dbl(string name, double min, double max, double def, string grp, string sd, string ld)
    {
        ParamDb[name] = new FloatParam(name, min, max, def, grp, AbstractParam.General, _order++, sd, ld);
    }
    private void Str(string name, string def, string grp, string sd, string ld)
    {
        ParamDb[name] = new StringParam(name, def, grp, AbstractParam.General, _order++, sd, ld);
    }
    private void Int4(string name, int min, int max, int d0, int d1, int d2, int d3, string grp, string sd, string ld)
    {
        int[] defs = { d0, d1, d2, d3 };
        _order++;
        for (int i = 0; i < 4; i++)
        {
            string fn = i + name[1..];
            ParamDb[fn] = new IntParam(fn, min, max, defs[i], grp, i, _order, sd, ld);
        }
    }
    private void Dbl4(string name, double min, double max, double d0, double d1, double d2, double d3, string grp, string sd, string ld)
    {
        double[] defs = { d0, d1, d2, d3 };
        _order++;
        for (int i = 0; i < 4; i++)
        {
            string fn = i + name[1..];
            ParamDb[fn] = new FloatParam(fn, min, max, defs[i], grp, i, _order, sd, ld);
        }
    }
}
