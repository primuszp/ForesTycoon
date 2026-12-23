namespace ForesTycoon.Tests;

public class ContentFilesTests
{
    private static void InLibrary(Action<string> test, params string[] files)
    {
        string root = Directory.CreateTempSubdirectory("content-library-").FullName;
        try {
            foreach (string file in files) {
                string path = Path.Combine(root, file); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, new byte[] { 1 });
            }
            test(root);
        } finally { Directory.Delete(root, true); }
    }
    private static string Shipped(string file) => Path.Combine(AppContext.BaseDirectory, file);
    private static void Same(string expected, string actual) => Assert.Equal(Path.GetFullPath(expected), Path.GetFullPath(actual));

    [Fact]
    public void TheLibraryComesBeforeTheShippedFiles() => InLibrary(root => {
        Same(Path.Combine(root, "own/models/rail-engine.glb"), ContentFiles.Find("Assets/Models/rail-engine.glb", root));
        Same(Path.Combine(root, "derived/depot.glb"), ContentFiles.Find("Assets/Licensed/depot.glb", root));
        Same(Path.Combine(root, "models/glb/Separate_assets_glb/building_009.glb"), ContentFiles.Find("Assets/Licensed/building_009.glb", root));
        Same(Path.Combine(root, "sound_fx/UI/a.wav"), ContentFiles.Find("Library/sound_fx/UI/a.wav", root));
    }, "own/models/rail-engine.glb", "derived/depot.glb", "models/glb/Separate_assets_glb/depot.glb", "models/glb/Separate_assets_glb/building_009.glb");

    [Fact]
    public void WhatTheLibraryLacksComesFromBesideTheGame() => InLibrary(root => {
        Same(Shipped("Assets/Models/rail-engine.glb"), ContentFiles.Find("Assets/Models/rail-engine.glb", root));
        Same(Shipped("Assets/Wildlife/elk.glb"), ContentFiles.Find("Assets/Wildlife/elk.glb", root));
        Same(Shipped("Assets/Licensed/depot.glb"), ContentFiles.Find("Assets/Licensed/depot.glb", null));
        Assert.False(File.Exists(ContentFiles.Find("Library/own/models/rail-engine.glb", null)));
    });

    [Theory]
    [InlineData("Library/../secret.glb")] [InlineData("Assets\\..\\..\\secret.glb")] [InlineData("C:/secret.glb")]
    public void APathCannotLeaveTheContentFolders(string file) => Assert.Throws<InvalidDataException>(() => ContentFiles.Find(file, "library"));

    [Fact]
    public void ExportedTexturesReadBackTheSameAndABadOneIsSkipped() => InLibrary(root => {
        byte[] built = ProceduralSurfaceTextures.Build(), changed = (byte[])built.Clone();
        int layer = ProceduralSurfaceTextures.Size * ProceduralSurfaceTextures.Size * 4;
        changed[3 * layer] ^= 0x40;
        for (int i = 0; i < ProceduralSurfaceTextures.Layers; i++)
            FramebufferCapture.WritePng(Path.Combine(root, ProceduralSurfaceTextures.FileName(i)), changed.AsSpan(i * layer, layer), ProceduralSurfaceTextures.Size, ProceduralSurfaceTextures.Size);
        FramebufferCapture.WritePng(Path.Combine(root, ProceduralSurfaceTextures.FileName(5)), new byte[16], 2, 2);
        File.WriteAllBytes(Path.Combine(root, ProceduralSurfaceTextures.FileName(6)), new byte[] { 1, 2, 3 });
        Assert.Equal(changed, ProceduralSurfaceTextures.WithOwn((byte[])built.Clone(), root));
        Assert.Same(built, ProceduralSurfaceTextures.WithOwn(built, Path.Combine(root, "missing")));
    });

    [Fact]
    public void TheEditorListsEachFileOnceAndPrefersTheLibrary() => InLibrary(root => {
        var own = Editor.ContentLibrary.Files(Editor.ContentGroup.Own, root);
        Assert.Contains("Library/own/models/rail-engine.glb", own);
        Assert.DoesNotContain("Assets/Models/rail-engine.glb", own);
        Assert.Contains("Assets/Models/rail-wagon.glb", own);
        Assert.Equal(new[] { "Library/sound_fx/UI/a.wav" }, Editor.ContentLibrary.Files(Editor.ContentGroup.Sounds, root));
        Assert.Empty(Editor.ContentLibrary.Files(Editor.ContentGroup.Sounds, null));
    }, "own/models/rail-engine.glb", "sound_fx/UI/a.wav", "sound_fx/UI/readme.txt");
}
