using AirMeta.SelfWeave.Runtime.Contracts;
using System.Text.Json;

namespace AirMeta.SelfWeave.Runtime.Tests;

[TestClass]
/// <summary><para>zh-cn:验证运行时契约、治理和序列化边界。</para><para>en-us:Verifies runtime contracts, governance, and serialization boundaries.</para></summary>
public sealed class RuntimeContractGuardTests
{
    [TestMethod]
    /// <summary><para>zh-cn:验证决策默认要求治理审查和追踪。</para><para>en-us:Verifies that decision defaults require governance review and tracing.</para></summary>
    public void DecisionDefaultsRequireGovernanceAndTrace()
    {
        var decision = new RuntimeDecision(
            RuntimeContractIdentity.Unspecified,
            "decision-1",
            "hash-1",
            ["explanation-ref-1"],
            new RuntimeGovernanceFlags(),
            ["output-ref-1"],
            new Dictionary<string, string> { ["scope"] = "public" });

        var violations = RuntimeContractGuard.ValidateDecision(decision);

        Assert.IsEmpty(violations);
        Assert.IsTrue(decision.GovernanceFlags.RequiresGovernanceReview);
        Assert.IsTrue(decision.GovernanceFlags.TraceRequired);
        Assert.IsFalse(decision.GovernanceFlags.AffectsStableState);
    }

    [TestMethod]
    /// <summary><para>zh-cn:验证稳定状态提案必须携带状态守卫。</para><para>en-us:Verifies that stable-state proposals require a state guard.</para></summary>
    public void StableStateProposalRequiresStateGuard()
    {
        var proposal = new RuntimeProposal(
            RuntimeContractIdentity.Unspecified,
            "proposal-1",
            "hash-1",
            ["explanation-ref-1"],
            new RuntimeGovernanceFlags(AffectsStableState: true),
            ["proposal-ref-1"],
            new Dictionary<string, string> { ["scope"] = "public" });

        var violations = RuntimeContractGuard.ValidateProposal(proposal);

        CollectionAssert.Contains(violations.ToList(), "stable_state_requires_governance_and_state_guard");
    }

    [TestMethod]
    /// <summary><para>zh-cn:验证兼容能力可通过版本协商。</para><para>en-us:Verifies that a compatible capability passes version negotiation.</para></summary>
    public void CompatibleCapabilityPassesVersionNegotiation()
    {
        var capability = CreateCapability();

        var result = RuntimeCompatibility.Evaluate(
            capability,
            RuntimeContractKind.RuntimeDecision,
            RuntimeContractVersions.Initial,
            RuntimeContractVersions.Initial,
            TimeSpan.FromSeconds(5));

        Assert.IsTrue(result.Compatible);
        Assert.AreEqual(CompatibilityStatus.Compatible, result.Status);
    }

    [TestMethod]
    /// <summary><para>zh-cn:验证决策序列化不暴露执行状态。</para><para>en-us:Verifies that decision serialization does not expose execution state.</para></summary>
    public void DecisionSerializationDoesNotExposeExecutionState()
    {
        var decision = new RuntimeDecision(
            RuntimeContractIdentity.Unspecified,
            "decision-1",
            "hash-1",
            ["explanation-ref-1"],
            new RuntimeGovernanceFlags(),
            ["output-ref-1"],
            new Dictionary<string, string> { ["scope"] = "public" });

        var json = RuntimeContractGuard.SerializeContract(decision);

        Assert.IsFalse(json.Contains("executed", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(json.Contains("persisted", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(json.Contains("governance_bypassed", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(json.Contains("stable_state_mutated", StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    /// <summary><para>zh-cn:验证插件握手不能替换运行时治理。</para><para>en-us:Verifies that a plugin handshake cannot replace runtime governance.</para></summary>
    public void PluginHandshakeCannotReplaceRuntimeGovernance()
    {
        var capability = CreateCapability();
        var manifest = new EnginePluginManifest(
            "plugin-1",
            "Runtime Plugin",
            "1.0.0",
            "RuntimePlugin.Create",
            PluginIsolationLevel.OutOfProcessAdapter,
            TimeSpan.FromSeconds(3),
            capability);

        var handshake = new EnginePluginHandshake(
            manifest,
            new CompatibilityResult(CompatibilityStatus.Compatible, "compatible", true, false, false),
            new RuntimeContractIdentity(capability.EngineId, capability.EngineVersion, capability.ContractVersion),
            MayReplaceRuntimeGovernance: true);

        var violations = RuntimeContractGuard.ValidatePluginHandshake(handshake);

        CollectionAssert.Contains(violations.ToList(), "plugin_must_not_replace_runtime_governance");
    }

    [TestMethod]
    /// <summary><para>zh-cn:验证依赖边界拒绝承载层和数据访问依赖。</para><para>en-us:Verifies that dependency boundaries reject carrier and data-access dependencies.</para></summary>
    public void DependencyBoundaryRejectsCarrierAndDataAccessDependencies()
    {
        var violations = RuntimeContractGuard.ValidateDependencyBoundary(
            ["System.Runtime", "Air.Cloud.Core", "Npgsql"],
            ["AirMeta.SelfWeave.Runtime", "AirMeta.SelfWeave.Repository.DbContexts"]);

        CollectionAssert.Contains(violations.ToList(), "forbidden_assembly_dependency:Air.Cloud.Core");
        CollectionAssert.Contains(violations.ToList(), "forbidden_assembly_dependency:Npgsql");
        CollectionAssert.Contains(violations.ToList(), "forbidden_namespace_dependency:AirMeta.SelfWeave.Repository.DbContexts");
    }

    [TestMethod]
    /// <summary><para>zh-cn:验证契约项目不引用运行时承载或数据访问包。</para><para>en-us:Verifies that the contract project references no runtime carrier or data-access packages.</para></summary>
    public void ContractProjectDoesNotReferenceRuntimeCarrierOrDataAccessPackages()
    {
        var projectFile = FindRepositoryRoot()
            .GetFiles("AirMeta.SelfWeave.Runtime.csproj", SearchOption.AllDirectories)
            .Single(file => file.FullName.Contains(@"\src\", StringComparison.OrdinalIgnoreCase));

        var projectXml = File.ReadAllText(projectFile.FullName);

        Assert.IsFalse(projectXml.Contains("ProjectReference", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(projectXml.Contains("PackageReference Include=\"Npgsql", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(projectXml.Contains("PackageReference Include=\"Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(projectXml.Contains("Air.Cloud", StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    /// <summary><para>zh-cn:验证公共契约可往返 JSON 序列化。</para><para>en-us:Verifies that public contracts round-trip through JSON serialization.</para></summary>
    public void PublicContractsRoundTripThroughJson()
    {
        var snapshot = new RuntimeContextSnapshot(
            "snapshot-1",
            RuntimeContractVersions.Initial,
            "hash-1",
            "runtime",
            DateTimeOffset.UnixEpoch,
            "context-1",
            ["ref-1"],
            new Dictionary<string, string> { ["scope"] = "public" });

        var json = RuntimeContractGuard.SerializeContract(snapshot);
        var roundTripped = RuntimeContractGuard.DeserializeContract<RuntimeContextSnapshot>(json);

        Assert.IsNotNull(roundTripped);
        Assert.AreEqual(snapshot.SnapshotHash, roundTripped.SnapshotHash);
        Assert.AreEqual(snapshot.Metadata["scope"], roundTripped.Metadata["scope"]);
        using var document = JsonDocument.Parse(json);
        Assert.AreEqual(JsonValueKind.Object, document.RootElement.ValueKind);
    }

    [TestMethod]
    /// <summary><para>zh-cn:验证初始快照可序列化。</para><para>en-us:Verifies that initial snapshots are serializable.</para></summary>
    public void InitialSnapshotsAreSerializable()
    {
        RuntimeSnapshot[] snapshots =
        [
            new RuntimeContextSnapshot("context-1", RuntimeContractVersions.Initial, "hash-context", "runtime", DateTimeOffset.UnixEpoch, "context-1", ["ref-1"], new Dictionary<string, string> { ["scope"] = "public" }),
            new RuntimeInputSnapshot("input-1", RuntimeContractVersions.Initial, "hash-input", "runtime", DateTimeOffset.UnixEpoch, "digest", ["ref-1"], new Dictionary<string, string> { ["source"] = "runtime" })
        ];

        foreach (var snapshot in snapshots)
        {
            var json = RuntimeContractGuard.SerializeContract(snapshot);

            Assert.IsTrue(json.Contains("snapshotId", StringComparison.Ordinal));
            Assert.IsTrue(json.Contains("snapshotHash", StringComparison.Ordinal));
            Assert.IsFalse(json.Contains("DbContext", StringComparison.OrdinalIgnoreCase));
        }
    }

    [TestMethod]
    /// <summary><para>zh-cn:验证初始决策和提案保留治理字段。</para><para>en-us:Verifies that initial decisions and proposals retain governance fields.</para></summary>
    public void InitialDecisionsAndProposalsKeepGovernanceFields()
    {
        EngineDecision[] decisions =
        [
            new RuntimeDecision(RuntimeContractIdentity.Unspecified, "decision-1", "hash-1", ["explanation-ref-1"], new RuntimeGovernanceFlags(), ["output-ref-1"], new Dictionary<string, string> { ["scope"] = "public" })
        ];

        EngineProposal[] proposals =
        [
            new RuntimeProposal(RuntimeContractIdentity.Unspecified, "proposal-1", "hash-1", ["explanation-ref-1"], new RuntimeGovernanceFlags(), ["proposal-ref-1"], new Dictionary<string, string> { ["scope"] = "public" })
        ];

        foreach (var decision in decisions)
        {
            Assert.IsEmpty(RuntimeContractGuard.ValidateDecision(decision));
            Assert.IsTrue(RuntimeContractGuard.SerializeContract(decision).Contains("governanceFlags", StringComparison.Ordinal));
        }

        foreach (var proposal in proposals)
        {
            Assert.IsEmpty(RuntimeContractGuard.ValidateProposal(proposal));
            Assert.IsTrue(RuntimeContractGuard.SerializeContract(proposal).Contains("governanceFlags", StringComparison.Ordinal));
        }
    }

    [TestMethod]
    /// <summary><para>zh-cn:验证兼容矩阵报告具体失败原因。</para><para>en-us:Verifies that the compatibility matrix reports specific failure reasons.</para></summary>
    public void CompatibilityMatrixReportsSpecificFailureReasons()
    {
        var capability = CreateCapability();

        var unsupportedContract = RuntimeCompatibility.Evaluate(
            new EngineCapability(
                capability.EngineId,
                capability.EngineName,
                capability.EngineVersion,
                capability.ContractVersion,
                [],
                capability.SupportedSnapshotVersions,
                capability.SupportedDecisionVersions,
                capability.MaxExecutionTime,
                capability.FallbackRequired,
                capability.DeterminismLevel,
                capability.TraceDisclosureLevel),
            RuntimeContractKind.RuntimeDecision,
            RuntimeContractVersions.Initial,
            RuntimeContractVersions.Initial,
            TimeSpan.FromSeconds(5));

        var unsupportedSnapshot = RuntimeCompatibility.Evaluate(
            capability,
            RuntimeContractKind.RuntimeDecision,
            "snapshot/2.0",
            RuntimeContractVersions.Initial,
            TimeSpan.FromSeconds(5));

        var unsupportedDecision = RuntimeCompatibility.Evaluate(
            capability,
            RuntimeContractKind.RuntimeDecision,
            RuntimeContractVersions.Initial,
            "decision/2.0",
            TimeSpan.FromSeconds(5));

        var timeout = RuntimeCompatibility.Evaluate(
            capability,
            RuntimeContractKind.RuntimeDecision,
            RuntimeContractVersions.Initial,
            RuntimeContractVersions.Initial,
            TimeSpan.FromMilliseconds(1));

        Assert.AreEqual(CompatibilityStatus.IncompatibleContract, unsupportedContract.Status);
        Assert.AreEqual(CompatibilityStatus.UnsupportedSnapshot, unsupportedSnapshot.Status);
        Assert.AreEqual(CompatibilityStatus.UnsupportedDecision, unsupportedDecision.Status);
        Assert.AreEqual(CompatibilityStatus.TimeoutRequired, timeout.Status);
    }

    [TestMethod]
    /// <summary><para>zh-cn:验证追踪校验拒绝私有披露字段。</para><para>en-us:Verifies that trace validation rejects private disclosure fields.</para></summary>
    public void TraceValidationRejectsPrivateDisclosure()
    {
        var trace = new RuntimeTrace(
            "trace-1",
            "cycle-1",
            RuntimeContractIdentity.Unspecified,
            "hash-1",
            "decision-1",
            ["private_parameters"],
            new RuntimeGovernanceFlags(),
            new GovernanceResult(GovernanceResultKind.Pending, ["review"], false, false, DateTimeOffset.UnixEpoch),
            false,
            DateTimeOffset.UnixEpoch);

        var violations = RuntimeContractGuard.ValidateTrace(trace);

        CollectionAssert.Contains(violations.ToList(), "trace_contains_forbidden_property:private_parameters");
    }

    [TestMethod]
    /// <summary><para>zh-cn:验证契约源文件保持在契约命名空间内。</para><para>en-us:Verifies that contract source files remain inside the contract namespace.</para></summary>
    public void ContractSourceFilesStayInsideContractNamespace()
    {
        var root = FindRepositoryRoot();
        var sourceFiles = Directory.GetFiles(
            Path.Combine(root.FullName, "src", "AirMeta.SelfWeave.Runtime", "Contracts"),
            "*.cs",
            SearchOption.AllDirectories)
            .Where(file =>
                !file.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase) &&
                !file.Contains(@"\obj\", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        foreach (var sourceFile in sourceFiles)
        {
            var content = File.ReadAllText(sourceFile);

            Assert.IsTrue(content.Contains("namespace AirMeta.SelfWeave.Runtime.Contracts;", StringComparison.Ordinal));
            Assert.IsFalse(content.Contains("namespace AirMeta.SelfWeave.Repository", StringComparison.Ordinal));
            Assert.IsFalse(content.Contains("namespace AirMeta.SelfWeave.Service", StringComparison.Ordinal));
            Assert.IsFalse(content.Contains("namespace AirMeta.SelfWeave.Domain", StringComparison.Ordinal));
        }
    }

    /// <summary><para>zh-cn:创建测试用引擎能力。</para><para>en-us:Creates the engine capability used by tests.</para></summary>
    private static EngineCapability CreateCapability()
    {
        return new EngineCapability(
            "engine-1",
            "Runtime Engine",
            "1.0.0",
            RuntimeContractVersions.Initial,
            [RuntimeContractKind.RuntimeDecision],
            [RuntimeContractVersions.Initial],
            [RuntimeContractVersions.Initial],
            TimeSpan.FromSeconds(2),
            false,
            DeterminismLevel.BoundedNondeterministic,
            TraceDisclosureLevel.PublicAudit);
    }

    /// <summary><para>zh-cn:定位运行时仓库根目录。</para><para>en-us:Locates the runtime repository root.</para></summary>
    private static DirectoryInfo FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AirMeta.SelfWeave.Runtime.slnx")))
            {
                return directory;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Repository root was not found.");
    }
}
