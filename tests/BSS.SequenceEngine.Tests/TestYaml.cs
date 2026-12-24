namespace BSS.SequenceEngine.Tests;

internal static class TestYaml
{
    /// <summary>A valid sequence whose two steps are written out of order.</summary>
    public static string Sequence(string id = "seq.test", string deviceClass = "laptop") => $$"""
        id: "{{id}}"
        schema_version: "1.0.0"
        metadata:
          title: "Test"
          device_class: "{{deviceClass}}"
          vendor: "dell"
          platform: "la-k031p"
          inherits: null
        steps:
          - step_id: "S2"
            order: 20
            state: "S0"
            name: "VCORE"
            rail_net: "+VCC_CORE"
            depends_on: ["S1"]
            checks: {}
          - step_id: "S1"
            order: 10
            state: "S5"
            name: "3V ALW"
            rail_net: "+3VALW"
            checks:
              voltage_dc: { min: 3.15, max: 3.45, nominal: 3.3, unit: "V" }
        """;
}
