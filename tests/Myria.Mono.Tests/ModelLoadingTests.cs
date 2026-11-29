using Microsoft.Xna.Framework;
using Myria.Mono.Models;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>The glTF loader and CPU skinning, against the real KayKit files shipped in Data/models.</summary>
public class ModelLoadingTests
{
    private static string File(params string[] parts) => Path.Combine(["Data", "models", .. parts]);

    [Fact]
    public void Knight_LoadsWithTheMediumRig_AndAPlausibleHeight()
    {
        var m = SkinnedModel.Load(File("characters", "Knight.glb"));
        Assert.True(m.Skeleton.IndexOf("handslot.r") >= 0);
        Assert.True(m.Skeleton.IndexOf("hips") >= 0);
        Assert.True(m.VertexCount > 1000);
        Assert.Single(m.Parts);                       // one texture
        Assert.NotNull(m.Parts[0].ImageBytes);
        Assert.InRange(m.Height, 1.5f, 4f);           // KayKit characters are about 2.5 units tall
        Assert.All(m.Weights.Chunk(4), w => Assert.Equal(1f, w.Sum(), 3));
    }

    [Fact]
    public void Animations_LoadByName_AndDriveARigWithADifferentBoneOrder()
    {
        var clips = AnimationClip.LoadAll(File("animations", "Rig_Medium_General.glb"));
        foreach (var name in new[] { "Idle_A", "Death_A", "Hit_A", "Interact", "Throw" })
            Assert.True(clips.ContainsKey(name), name);
        var moves = AnimationClip.LoadAll(File("animations", "Rig_Medium_MovementBasic.glb"));
        Assert.True(moves.ContainsKey("Running_A") && moves.ContainsKey("Walking_A"));

        // Mage.glb lists the bones in another order than the animation file: binding is by name.
        var mage = SkinnedModel.Load(File("characters", "Mage.glb"));
        var anim = new Animator(mage);
        anim.Play(moves["Running_A"]);
        anim.Update(0.2f);
        anim.Skin(Color.White);
        Assert.All(anim.Vertices, v => Assert.False(float.IsNaN(v.Position.X) || float.IsNaN(v.Position.Y)));
        float top = anim.Vertices.Max(v => v.Position.Y), bottom = anim.Vertices.Min(v => v.Position.Y);
        Assert.InRange(top - bottom, mage.Height * 0.7f, mage.Height * 1.3f);   // still upright, not exploded
        Assert.NotNull(anim.NodeWorld("handslot.r"));
    }

    [Fact]
    public void AClipPlayedOnce_HoldsItsLastFrame()
    {
        var clips = AnimationClip.LoadAll(File("animations", "Rig_Medium_General.glb"));
        var anim = new Animator(SkinnedModel.Load(File("characters", "Skeleton_Minion.glb")));
        anim.Play(clips["Death_A"], loop: false);
        anim.Update(10f);
        Assert.True(anim.Finished);
        Assert.Equal(clips["Death_A"].Duration, anim.Time, 3);
    }

    /// <summary>The library's rule: a bare name is a KayKit character, a path is under Data/models.</summary>
    private static string CharacterFile(string model) =>
        model.Contains('/') ? File(model.Split('/')) + ".glb" : File("characters", model + ".glb");

    [Fact]
    public void EveryMonster_HasAModel_AndTheQuaterniusOnesBringTheirOwnClips()
    {
        var cfg = ModelConfig.Parse(System.IO.File.ReadAllText(File("models.json")));
        using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(Path.Combine("Data", "common", "monsters.json")));
        foreach (var m in doc.RootElement.EnumerateArray())
        {
            string key = m.GetProperty("Name").GetString()!;
            Assert.True(cfg.ForMonster(key) is not null, $"{key} has no model");
        }

        foreach (var model in cfg.Monsters.Values.Select(s => s.Model).Where(n => n.StartsWith("monsters/")).Distinct())
        {
            var clips = AnimationClip.LoadAll(CharacterFile(model));
            foreach (var role in new[] { "idle", "walk", "attack", "hit", "death" })
                Assert.True(cfg.Clips[role].Any(clips.ContainsKey), $"{model}: no clip for {role}");
            // ...and they drive its own rig (by name), not the KayKit one.
            var anim = new Animator(SkinnedModel.Load(CharacterFile(model)));
            anim.Play(clips[cfg.Clips["walk"].First(clips.ContainsKey)]);
            anim.Update(0.2f);
            anim.Skin(Color.White);
            Assert.All(anim.Vertices, v => Assert.False(float.IsNaN(v.Position.Y)));
        }
    }

    [Fact]
    public void WarmUp_ParsesEverything_AndNeverThrows()
    {
        ModelLibrary.WarmUp(Path.Combine("Data", "no-such-models-folder"));   // nothing there: no-op
        var sw = System.Diagnostics.Stopwatch.StartNew();
        ModelLibrary.WarmUp(Path.Combine("Data", "models"));
        var first = sw.Elapsed;
        sw.Restart();
        ModelLibrary.WarmUp(Path.Combine("Data", "models"));                   // all cached now
        Assert.True(sw.Elapsed < first, $"second warm-up {sw.Elapsed} not faster than the first {first}");
    }

    [Fact]
    public void EveryCharacterModel_ParsesCorrectly_WhenLoadedInParallel()
    {
        // The library parses all figures on background threads at world load (no GPU involved).
        var files = Directory.GetFiles(File("characters"), "*.glb").Concat(Directory.GetFiles(File("monsters"), "*.glb")).ToList();
        var results = new System.Collections.Concurrent.ConcurrentDictionary<string, (int Verts, int Clips)>();
        Parallel.ForEach(files, f => results[f] = (SkinnedModel.Load(f).VertexCount, AnimationClip.LoadAll(f).Count));
        Assert.Equal(files.Count, results.Count);
        foreach (var f in files.Take(5))   // the same as a plain sequential load
            Assert.Equal(SkinnedModel.Load(f).VertexCount, results[f].Verts);
        Assert.All(results.Values, r => Assert.True(r.Verts > 0));
    }

    [Fact]
    public void EveryClipASpecNames_Exists_InTheSharedFilesOrTheModelsOwn()
    {
        var cfg = ModelConfig.Parse(System.IO.File.ReadAllText(File("models.json")));
        var shared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in cfg.Animations)
            foreach (var name in AnimationClip.LoadAll(File(file.Split('/'))).Keys) shared.Add(name);
        Assert.Contains("Melee_2H_Attack_Chop", shared);   // the combat files are loaded

        var specs = cfg.Classes.Values.Concat(cfg.Monsters.Values).Append(cfg.ForClass(null)).Where(s => s.Clips != null);
        foreach (var spec in specs)
        {
            var own = spec.Model.Contains('/') ? AnimationClip.LoadAll(CharacterFile(spec.Model)).Keys.ToHashSet() : [];
            foreach (var (role, clip) in spec.Clips!)
                Assert.True(shared.Contains(clip) || own.Contains(clip), $"{spec.Model} {role}: no clip {clip}");
        }
    }

    [Fact]
    public void EveryModelNamedInModelsJson_ExistsAndLoads()
    {
        var cfg = ModelConfig.Parse(System.IO.File.ReadAllText(File("models.json")));
        var specs = cfg.Classes.Values.Concat(cfg.Monsters.Values).Append(cfg.ForClass(null)).ToList();
        foreach (var model in specs.Select(s => s.Model).Concat(cfg.Npcs).Distinct())
            Assert.True(SkinnedModel.Load(CharacterFile(model)).VertexCount > 0, model);
        foreach (var w in specs.SelectMany(s => new[] { s.Right, s.Left }).OfType<string>().Distinct())
            Assert.NotEmpty(StaticModel.Load(File("weapons", w + ".gltf")).Positions);

        var scenery = cfg.Scenery.Kinds.Values.SelectMany(k => k.Models).Concat(cfg.Scenery.Buildings.Values).Distinct().ToList();
        Assert.NotEmpty(scenery);
        foreach (var path in scenery)
        {
            var m = StaticModel.Load(File(path));
            Assert.True(m.Size.Y > 0f, path);
            Assert.All(m.Parts, p => Assert.NotEmpty(p.Indices));
        }
        Assert.All(cfg.Scenery.Kinds.Values.SelectMany(k => k.Extras), e => Assert.True(cfg.Scenery.Kinds.ContainsKey(e), e));
    }

    [Fact]
    public void Weapons_LoadAsStaticModels_WithTheirSideTexture()
    {
        var sword = StaticModel.Load(File("weapons", "sword_1handed.gltf"));
        Assert.NotEmpty(sword.Positions);
        Assert.Contains(sword.Parts, p => p.ImageBytes != null);
    }
}
