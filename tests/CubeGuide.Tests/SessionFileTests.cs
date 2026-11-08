using System.Text.Json.Nodes;
using CubeGuide.Core;
using CubeGuide.Core.Persistence;

namespace CubeGuide.Tests;

public class SessionFileTests
{
    private static CubeSession SampleSession(int step = 2)
    {
        var scramble = MoveNotation.ParseSequence("R U F' L2 D B'");
        var start = CubeState.CreateSolved();
        start.ApplyMoves(scramble);
        return new CubeSession(start, MoveNotation.Invert(scramble), step);
    }

    private static string Modify(string json, Action<JsonObject> change)
    {
        var node = JsonNode.Parse(json)!.AsObject();
        change(node);
        return node.ToJsonString();
    }

    [Fact]
    public void RoundTrip_PreservesEverything()
    {
        var session = SampleSession(step: 3);
        var loaded = SessionFile.Deserialize(SessionFile.Serialize(session));

        Assert.Equal(session.StartState, loaded.StartState);
        Assert.Equal(session.Solution, loaded.Solution);
        Assert.Equal(3, loaded.CurrentStep);
    }

    [Fact]
    public void Json_ContainsOrientationReference()
    {
        var json = JsonNode.Parse(SessionFile.Serialize(SampleSession()))!;
        Assert.Equal("Green", (string?)json["orientation"]!["front"]);
        Assert.Equal("White", (string?)json["orientation"]!["up"]);
    }

    [Fact]
    public void IncompleteCube_WithoutSolution_CanBeSavedAndLoaded()
    {
        var cube = CubeState.CreateSolved();
        cube.ClearAllButCenters();
        var loaded = SessionFile.Deserialize(SessionFile.Serialize(new CubeSession(cube, null, 0)));
        Assert.Equal(cube, loaded.StartState);
        Assert.Null(loaded.Solution);
    }

    [Theory]
    [InlineData("{ bu json değil")]
    [InlineData("null")]
    [InlineData("{}")]
    public void Garbage_IsRejected(string json) =>
        Assert.Throws<SessionFileException>(() => SessionFile.Deserialize(json));

    [Fact]
    public void WrongVersion_IsRejected()
    {
        string json = Modify(SessionFile.Serialize(SampleSession()), o => o["version"] = 99);
        var ex = Assert.Throws<SessionFileException>(() => SessionFile.Deserialize(json));
        Assert.Contains("sürüm", ex.Message);
    }

    [Fact]
    public void BadColorLetter_IsRejected()
    {
        string json = Modify(SessionFile.Serialize(SampleSession()), o => o["startState"]!["U"] = "WWWWXWWWW");
        var ex = Assert.Throws<SessionFileException>(() => SessionFile.Deserialize(json));
        Assert.Contains("'X'", ex.Message);
    }

    [Fact]
    public void TamperedSolution_IsRejected()
    {
        string json = Modify(SessionFile.Serialize(SampleSession()), o => o["solution"] = "R U R' U'");
        var ex = Assert.Throws<SessionFileException>(() => SessionFile.Deserialize(json));
        Assert.Contains("çözmüyor", ex.Message);
    }

    [Fact]
    public void InvalidCubeWithSolution_IsRejected()
    {
        // İki rengi yer değiştirerek kenarı ters çevir → küp geçersiz.
        var session = SampleSession();
        var cube = session.StartState.Clone();
        int a = CubieDefinitions.EdgeFacelets[0][0], b = CubieDefinitions.EdgeFacelets[0][1];
        (cube[a], cube[b]) = (cube[b], cube[a]);
        string json = SessionFile.Serialize(session with { StartState = cube });
        var ex = Assert.Throws<SessionFileException>(() => SessionFile.Deserialize(json));
        Assert.Contains("geçersiz", ex.Message);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(7)]
    public void StepOutOfRange_IsRejected(int step)
    {
        string json = Modify(SessionFile.Serialize(SampleSession()), o => o["currentStep"] = step);
        Assert.Throws<SessionFileException>(() => SessionFile.Deserialize(json));
    }

    [Fact]
    public void OrientationMismatch_IsRejected()
    {
        string json = Modify(SessionFile.Serialize(SampleSession()), o => o["orientation"]!["front"] = "Red");
        var ex = Assert.Throws<SessionFileException>(() => SessionFile.Deserialize(json));
        Assert.Contains("Yön referansı", ex.Message);
    }

    [Fact]
    public void NumericOrientation_IsRejected()
    {
        string json = Modify(SessionFile.Serialize(SampleSession()), o => o["orientation"]!["front"] = "3");
        Assert.Throws<SessionFileException>(() => SessionFile.Deserialize(json));
    }

    [Fact]
    public void MissingFace_IsRejected()
    {
        string json = Modify(SessionFile.Serialize(SampleSession()), o => o["startState"]!.AsObject().Remove("B"));
        var ex = Assert.Throws<SessionFileException>(() => SessionFile.Deserialize(json));
        Assert.Contains("(B)", ex.Message);
    }
}
