using System;
using System.Collections.Generic;
using ForesTycoon.Rules;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon.Editor;

internal enum EditorPage { Map, Soils, Biomes, Species, Missions, Vehicles, Parameters, Presentation, Sounds, Content, Rules, Relations, Trial }
internal enum RelationsTab { Map, Objects, Fields }
internal enum MapLayer { Soil, Elevation, Zones, Biomes, Ground, Water, GroundWater, Forest, Tracks, Trafficability }
internal enum ForestMode { Paint, Parcels, Trees, Thinning }
internal enum StructureTool { Select, Macadam, Asphalt, Dirt, SkidTrail, Sawmill, Depot, Railway, PassingPlace, Siding, GameFixture }

/// <summary>Per-window presentation choices. None of these fields is part of a saved rule project.</summary>
internal sealed class EditorUiState
{
    internal EditorPage Page;
    internal bool? NavigationCompact;
    internal readonly MapUiState Map = new();
    internal readonly CurrentRulesUiState SystemMap = new();
    internal readonly VehicleGeometryUiState Vehicles = new();
    internal readonly BehaviorViewUiState Behaviors = new(), Expression = new(), FlowEquation = new();
    internal readonly DynamicsViewUiState Dynamics = new();
    internal readonly BiomeUiState Biomes = new();
    internal readonly TrialUiState Trial = new();
    internal int SelectedMission;
    internal readonly RuleWorkspaceUiState Rules = new();
    internal readonly RelationsUiState Relations = new();
    internal readonly SoilUiState Soils = new();
    internal readonly SpeciesUiState Species = new();
    internal readonly TreePreviewUiState Tree = new();
}
/// <summary>The Kapcsolatok page's open tab.</summary>
internal sealed class RelationsUiState
{
    internal RelationsTab Tab;
}
internal sealed class MapUiState
{
    internal MapLayer Layer;
    internal ForestMode ForestMode;
    internal int ThinningPercent = 30;
    internal int BrushSoil = 1, BrushSize = 2, SelectedTile = -1, Seed, ElevationTool, WaterTool, BrushSpecies;
    internal float SpringRate = 300;
    internal int? ReliefDraft;
    internal readonly HashSet<int> Stroke = new();
    internal bool StrokeCancelled;
    internal int LastBrushTile = -1;
    internal StructureTool StructureTool;
    internal int TracksTab;   // 0: saved starting estate, 1: test world only
    internal int RoadStart = -1;
    internal string HighlightedStructure;
    internal bool ShowStructureBuffers = true;
}
internal sealed class SoilUiState { internal int Selected; internal bool ScrollToProfile; }
internal sealed class SpeciesUiState { internal int Selected, Tab; }
internal sealed class TreePreviewUiState
{
    internal int Phase, Light = 2, Variant, Season = 1, Mode, PanMode = -1, HoveredLevel = -1, ShownLevel = -1;
    internal int? TestLevel;
    internal bool ShowAllParameters, TrueScale = true, Compare = true, SeeThrough, LeafPoints = true;
    internal float Yaw = .6f, Pitch = .28f, Zoom = 1;
    internal Vec2 Pan;
    internal string Filter = "";
}

internal sealed class RuleWorkspaceUiState
{
    internal readonly HashSet<string> EmptyGroups = new(StringComparer.CurrentCulture);
    internal readonly Dictionary<string, string> FieldPickerObjects = new();
    internal RuleFieldDefinition NewField = new() { Name = "saját.", Scope = "tile" };
    internal bool TemplateSpecific;
    internal string LibrarySearch = "", TemplateTarget = "";
    internal string TransferPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ForesTycoon", "rules", "sablonok.json");
    internal int SelectedBookRule;
    internal int? InitialBookSelection;
    internal string RuleFilter = "";
    internal string ActiveCommonKey;
    internal string CommonSelection;
    internal string ExpressionKey;
    internal string ExpressionSource;
    internal bool EditRuleCalculation;
    internal int SelectedCalculation = -1;
    internal int SelectedInfluence;
    internal int SelectedTerm;
    internal int InfluencePreviewId = -1;
    internal float InfluencePreviewYears = .1f;
    internal int RuleCardTab = (int)ForesTycoon.Editor.RuleCardTab.Graph;
    internal bool ScrollRuleCard;
    internal string RequestedResponseOff;
    internal double RequestedResponseValue;
    internal string NewRuleGroup = "";
    internal string SelectedObject;
    internal string ObjectFilter = "";
    internal bool OverviewOnlyShared;
    /// <summary>Shared by the Kapcsolatok tabs: the field picked on Mezők, and the object whose fields Mezők shows.</summary>
    internal string SelectedField, FieldsOfObject, FieldSearch = "";
    internal string CommonFilter = "";
    internal ForesTycoon.Editor.Core.RuleKind? KindFilter;
    internal bool ChangedOnly;
    internal int PassageTile = -1;
    internal int PassageKind;
    internal float PassageMass = 36000;
    internal float PassageFill = 1;
}

internal sealed class BiomeUiState { internal int Selected, Tab, Material; }
internal enum TrialBase { DefaultRules, Saved }
internal sealed class TrialUiState { internal int Intensity = 25, Seconds = 60, Map; internal TrialBase Base; }

internal sealed class CurrentRulesUiState
{
    internal string Module = "", Selected = "", Search = "", Dragging, Hovered;
    internal Vec2 Pan = new(10, 10);
    internal float Zoom = .85f;
    internal bool FitRequested = true;
}
internal sealed class VehicleGeometryUiState { internal int Kind, Tab; internal int? TabBeforeFireTruck; }
internal sealed class BehaviorViewUiState
{
    internal string SelectedGraph, SelectedNode, SelectedController, SelectedState, TargetSearch = "", Dragging, Linking;
    internal Vec2 Pan = new(20, 20);
    internal float Zoom = .85f;
}
internal sealed class DynamicsViewUiState { internal string SelectedStock; }
