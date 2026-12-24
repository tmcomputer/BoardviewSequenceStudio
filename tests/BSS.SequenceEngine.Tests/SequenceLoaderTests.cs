using System.Globalization;
using BSS.SequenceEngine.Models;

namespace BSS.SequenceEngine.Tests;

public sealed class SequenceLoaderTests : IDisposable
{
    // Copies of data/sequences, placed next to the test assembly by the project file.
    private static readonly string SampleRoot = Path.Combine(AppContext.BaseDirectory, "sequences");

    private readonly string _root = Directory.CreateTempSubdirectory("bss-seq-").FullName;
    private readonly SequenceLoader _loader = new();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData(DeviceClass.Laptop, "seq.laptop.dell.la_k031p.rev1")]
    [InlineData(DeviceClass.DesktopPc, "seq.desktop_pc.asus.z690.rev1")]
    [InlineData(DeviceClass.Vga, "seq.vga.nvidia.ga106.rtx3060.rev1")]
    public async Task LoadDirectoryAsync_ProjectSamples_FiltersByDeviceClass(DeviceClass deviceClass, string expectedId)
    {
        var result = await _loader.LoadDirectoryAsync(SampleRoot, deviceClass);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Empty(result.Warnings);
        Assert.All(result.Value!, sequence => Assert.Equal(deviceClass, sequence.Metadata.DeviceClass));
        Assert.Contains(result.Value!, sequence => sequence.Id == expectedId);
    }

    [Fact]
    public async Task LoadFileAsync_ProjectSample_ReadsEveryField()
    {
        var path = Path.Combine(SampleRoot, "laptop", "dell", "latitude-5420-compal-la-k031p.seq.yaml");

        var result = await _loader.LoadFileAsync(path);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        var sequence = result.Value!;
        Assert.Equal(path, sequence.SourcePath);
        Assert.Equal("1.0.0", sequence.SchemaVersion);
        Assert.Equal(new SequenceMetadata("Dell Latitude 5420 (LA-K031P) Power Sequence", DeviceClass.Laptop,
            "dell", "la-k031p", "tiger-lake", "rev1.0", null), sequence.Metadata);

        var step = Assert.Single(sequence.Steps);
        Assert.Equal(("LAP-01", 10, "S5", "Nguồn chờ 3V/5V ALW", "+3VALW"),
            (step.StepId, step.Order, step.State, step.Name, step.RailNet));
        Assert.Empty(step.DependsOn);
        Assert.Equal(new SequenceCheck(3.15, 3.45, 3.3, "V"), step.Checks["voltage_dc"]);
        var branch = Assert.Single(step.FaultBranches);
        Assert.Equal(("voltage_out_of_range", "rail_missing"), (branch.Condition, branch.Severity));
        Assert.Equal(["Chạm rail ALW", "Lỗi IC 3V/5V"], branch.LikelyCauses);
    }

    [Fact]
    public async Task LoadDirectoryAsync_BrokenFile_IsSkippedWithWarning()
    {
        Write("a/good.seq.yaml", TestYaml.Sequence());
        Write("a/broken.seq.yaml", "id: [");
        Write("a/other.yaml", "id: [");

        var result = await _loader.LoadDirectoryAsync(_root, DeviceClass.Laptop);

        Assert.True(result.IsSuccess);
        Assert.Single(result.Value!);
        Assert.Contains("broken.seq.yaml", Assert.Single(result.Warnings));
    }

    [Fact]
    public async Task LoadDirectoryAsync_UsesMetadataNotFolder_AndNullLoadsAll()
    {
        Write("laptop/x.seq.yaml", TestYaml.Sequence("seq.x", "vga"));
        Write("laptop/y.seq.yaml", TestYaml.Sequence("seq.y"));

        var laptops = await _loader.LoadDirectoryAsync(_root, DeviceClass.Laptop);
        var all = await _loader.LoadDirectoryAsync(_root);

        Assert.Equal(["seq.y"], laptops.Value!.Select(sequence => sequence.Id));
        Assert.Equal(["seq.x", "seq.y"], all.Value!.Select(sequence => sequence.Id));
    }

    [Fact]
    public async Task LoadDirectoryAsync_DuplicateId_Warns()
    {
        Write("1.seq.yaml", TestYaml.Sequence());
        Write("2.seq.yaml", TestYaml.Sequence());

        var result = await _loader.LoadDirectoryAsync(_root);

        Assert.Equal(2, result.Value!.Count);
        Assert.Contains("already used", Assert.Single(result.Warnings));
    }

    [Fact]
    public async Task MissingPaths_Fail()
    {
        var missing = Path.Combine(_root, "missing");

        Assert.Equal("DIRECTORY_NOT_FOUND", (await _loader.LoadDirectoryAsync(missing)).ErrorCode);
        Assert.Equal("FILE_NOT_FOUND", (await _loader.LoadFileAsync(missing)).ErrorCode);
    }

    [Fact]
    public void Parse_SortsStepsByOrder()
    {
        var result = _loader.Parse(TestYaml.Sequence());

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Empty(result.Warnings);
        Assert.Equal(["S1", "S2"], result.Value!.Steps.Select(step => step.StepId));
    }

    [Theory]
    [InlineData("", "EMPTY_FILE")]
    [InlineData("# comment only", "EMPTY_FILE")]
    [InlineData("just text", "INVALID_YAML")]
    [InlineData("- a\n- b", "INVALID_YAML")]
    [InlineData("id: \"unterminated", "INVALID_YAML")]
    [InlineData("id: a\nid: b", "INVALID_YAML")]
    [InlineData("\0\u0001\uFFFD", "INVALID_YAML")]
    public void Parse_CorruptContent_FailsWithoutThrowing(string yaml, string expectedCode)
    {
        var result = _loader.Parse(yaml);

        Assert.False(result.IsSuccess);
        Assert.Null(result.Value);
        Assert.Equal(expectedCode, result.ErrorCode);
    }

    [Theory]
    [InlineData("id: \"seq.test\"", "id: \"SEQ.Test\"", "id 'SEQ.Test'")]
    [InlineData("schema_version: \"1.0.0\"", "", "schema_version")]
    [InlineData("device_class: \"laptop\"", "device_class: \"phone\"", "metadata.device_class 'phone'")]
    [InlineData("order: 20", "order: 0", "steps[0].order")]
    [InlineData("rail_net: \"+VCC_CORE\"", "", "steps[0].rail_net")]
    [InlineData("checks: {}", "", "steps[0].checks")]
    public void Parse_SchemaViolation_NamesTheField(string oldText, string newText, string expected)
    {
        var yaml = TestYaml.Sequence();
        Assert.Contains(oldText, yaml);

        var result = _loader.Parse(yaml.Replace(oldText, newText));

        Assert.Equal("SCHEMA_VIOLATION", result.ErrorCode);
        Assert.Contains(expected, result.ErrorMessage);
    }

    [Fact]
    public void Parse_NoSteps_Fails()
    {
        var yaml = TestYaml.Sequence();
        var result = _loader.Parse(yaml[..yaml.IndexOf("steps:", StringComparison.Ordinal)] + "steps: []");

        Assert.Equal("SCHEMA_VIOLATION", result.ErrorCode);
        Assert.Contains("steps", result.ErrorMessage);
    }

    [Theory]
    [InlineData("depends_on: [\"S1\"]", "depends_on: [\"S9\"]", "unknown step 'S9'")]
    [InlineData("step_id: \"S2\"", "step_id: \"S1\"", "more than once")]
    [InlineData("inherits: null", "inherits: \"seq.base\"", "metadata.inherits")]
    [InlineData("checks: {}", "checks: { pulse: true }", "steps[0].checks.pulse")]
    [InlineData("checks: {}", "checks: { v: { min: abc } }", "steps[0].checks.v.min")]
    public void Parse_SuspiciousContent_LoadsWithWarning(string oldText, string newText, string expected)
    {
        var yaml = TestYaml.Sequence();
        Assert.Contains(oldText, yaml);

        var result = _loader.Parse(yaml.Replace(oldText, newText));

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Contains(expected, Assert.Single(result.Warnings));
    }

    [Fact]
    public void Parse_DecimalPoint_DoesNotDependOnCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("vi-VN");
            var result = _loader.Parse(TestYaml.Sequence());
            Assert.Equal(3.15, result.Value!.Steps[0].Checks["voltage_dc"].Min);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    private void Write(string relativePath, string content)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
