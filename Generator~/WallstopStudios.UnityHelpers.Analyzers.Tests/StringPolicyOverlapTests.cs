// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Analyzers.Tests
{
    using System;
    using System.Collections.Immutable;
    using System.Linq;
    using System.Threading;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;
    using Microsoft.CodeAnalysis.Diagnostics;
    using NUnit.Framework;

    /// <summary>Pins which of the two string rules reports a place that both know (#1695).</summary>
    [TestFixture]
    public sealed class StringPolicyOverlapTests
    {
        private const string EqualityRule = "WUH018";
        private const string MethodRule = "WUH030";

        private static readonly MetadataReference CoreLibrary = MetadataReference.CreateFromFile(
            typeof(object).Assembly.Location
        );

        private static readonly string[] Operators = { "left == right", "left != \"value\"" };

        private static readonly string[] SharedCalls =
        {
            "string.Equals(left, right)",
            "left.Equals(right)",
            "string.Compare(left, right)",
            "string.Compare(left, right, true)",
            "string.Compare(left, 0, right, 0, 1)",
            "left.StartsWith(right)",
            "left?.StartsWith(right)",
            "left.EndsWith(right)",
            "left.IndexOf(right)",
            "left.IndexOf(value: right)",
            "left.IndexOf(right, 0)",
            "left.IndexOf(right, 0, 1)",
            "left.LastIndexOf(right)",
            "left.LastIndexOf(right, 0)",
            "left.LastIndexOf(right, 0, 1)",
            "left.ToLower()",
            "left.ToUpper()",
        };

        private static readonly string[] MethodRuleCalls =
        {
            "string.Equals(left, null)",
            "left.Equals((string)null)",
        };

        private static readonly string[] QuietExpressions =
        {
            "left == null",
            "left.Equals((object)right)",
            "left.IndexOf('x')",
            "left.StartsWith(right, System.StringComparison.Ordinal)",
            "left.ToLowerInvariant()",
        };

        private static Diagnostic[] Analyze(
            string expression,
            ReportDiagnostic equalityRule,
            ReportDiagnostic methodRule
        )
        {
            return Analyze(
                expression,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary
                ).WithSpecificDiagnosticOptions(
                    ImmutableDictionary<string, ReportDiagnostic>
                        .Empty.Add(EqualityRule, equalityRule)
                        .Add(MethodRule, methodRule)
                )
            );
        }

        private static Diagnostic[] Analyze(string expression, CSharpCompilationOptions options)
        {
            CSharpCompilation compilation = CSharpCompilation.Create(
                "Consumer",
                new[]
                {
                    CSharpSyntaxTree.ParseText(
                        "public static class Subject { public static object Run(string left, string right) { return "
                            + expression
                            + "; } }",
                        new CSharpParseOptions(LanguageVersion.CSharp9)
                    ),
                },
                new[] { CoreLibrary },
                options
            );
            Assert.IsEmpty(
                compilation
                    .GetDiagnostics()
                    .Where(item => item.Severity == DiagnosticSeverity.Error)
                    .Select(item => item.ToString())
                    .ToArray(),
                "The consumer must compile."
            );
            return compilation
                .WithAnalyzers(
                    ImmutableArray.Create<DiagnosticAnalyzer>(
                        new StringEqualityAnalyzer(),
                        new StringComparisonPolicyAnalyzer()
                    )
                )
                .GetAnalyzerDiagnosticsAsync()
                .GetAwaiter()
                .GetResult()
                .ToArray();
        }

        private static string TextOf(Diagnostic diagnostic)
        {
            return diagnostic
                .Location.SourceTree.GetText()
                .ToString(diagnostic.Location.SourceSpan);
        }

        private static void AssertReportedOnce(
            Diagnostic[] reported,
            string rule,
            DiagnosticSeverity severity = DiagnosticSeverity.Warning
        )
        {
            CollectionAssert.AreEqual(new[] { rule }, reported.Select(item => item.Id).ToArray());
            Assert.AreEqual(severity, reported[0].Severity);
        }

        [TestCaseSource(nameof(SharedCalls))]
        [TestCaseSource(nameof(MethodRuleCalls))]
        public void BothRulesReportAMethodCallOnce(string expression)
        {
            AssertReportedOnce(
                Analyze(expression, ReportDiagnostic.Warn, ReportDiagnostic.Warn),
                MethodRule
            );
        }

        [TestCaseSource(nameof(Operators))]
        public void BothRulesReportAnOperatorOnce(string expression)
        {
            AssertReportedOnce(
                Analyze(expression, ReportDiagnostic.Warn, ReportDiagnostic.Warn),
                EqualityRule
            );
        }

        [TestCaseSource(nameof(QuietExpressions))]
        public void BothRulesLeaveExplicitPoliciesAlone(string expression)
        {
            Assert.IsEmpty(Analyze(expression, ReportDiagnostic.Warn, ReportDiagnostic.Warn));
        }

        [TestCaseSource(nameof(SharedCalls))]
        [TestCaseSource(nameof(Operators))]
        public void TheEqualityRuleAloneReportsCallsAndOperators(string expression)
        {
            foreach (
                ReportDiagnostic off in new[]
                {
                    ReportDiagnostic.Default,
                    ReportDiagnostic.Suppress,
                }
            )
            {
                AssertReportedOnce(Analyze(expression, ReportDiagnostic.Warn, off), EqualityRule);
            }
        }

        [TestCaseSource(nameof(SharedCalls))]
        [TestCaseSource(nameof(MethodRuleCalls))]
        public void TheMethodRuleAloneReportsCalls(string expression)
        {
            AssertReportedOnce(
                Analyze(expression, ReportDiagnostic.Suppress, ReportDiagnostic.Warn),
                MethodRule
            );
        }

        [TestCaseSource(nameof(Operators))]
        public void TheMethodRuleAloneLeavesOperatorsAlone(string expression)
        {
            Assert.IsEmpty(Analyze(expression, ReportDiagnostic.Suppress, ReportDiagnostic.Warn));
        }

        [TestCase(ReportDiagnostic.Error, ReportDiagnostic.Warn, EqualityRule)]
        [TestCase(ReportDiagnostic.Warn, ReportDiagnostic.Info, EqualityRule)]
        [TestCase(ReportDiagnostic.Warn, ReportDiagnostic.Hidden, EqualityRule)]
        [TestCase(ReportDiagnostic.Warn, ReportDiagnostic.Error, MethodRule)]
        [TestCase(ReportDiagnostic.Info, ReportDiagnostic.Warn, MethodRule)]
        [TestCase(ReportDiagnostic.Error, ReportDiagnostic.Error, MethodRule)]
        public void TheStricterRuleReportsASharedCall(
            ReportDiagnostic equalityRule,
            ReportDiagnostic methodRule,
            string expected
        )
        {
            bool isError =
                equalityRule == ReportDiagnostic.Error || methodRule == ReportDiagnostic.Error;
            foreach (string expression in SharedCalls)
            {
                AssertReportedOnce(
                    Analyze(expression, equalityRule, methodRule),
                    expected,
                    isError ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning
                );
            }
        }

        [Test]
        public void ACallThatOnlyTheMethodRuleKnowsIsReportedAtAnySeverity()
        {
            foreach (string expression in MethodRuleCalls)
            {
                AssertReportedOnce(
                    Analyze(expression, ReportDiagnostic.Error, ReportDiagnostic.Warn),
                    MethodRule
                );
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void NoCombinationOfSettingsLosesOrRepeatsACall(bool forOneFile)
        {
            ReportDiagnostic?[] settings =
            {
                null,
                ReportDiagnostic.Suppress,
                ReportDiagnostic.Hidden,
                ReportDiagnostic.Warn,
                ReportDiagnostic.Error,
            };
            foreach (ReportDiagnostic? equalityRule in settings)
            foreach (ReportDiagnostic? methodRule in settings)
            foreach (ReportDiagnostic? equalityConfig in settings)
            foreach (ReportDiagnostic? methodConfig in settings)
            {
                ImmutableDictionary<string, ReportDiagnostic> ruleset = ImmutableDictionary<
                    string,
                    ReportDiagnostic
                >.Empty;
                if (equalityRule.HasValue)
                {
                    ruleset = ruleset.Add(EqualityRule, equalityRule.Value);
                }
                if (methodRule.HasValue)
                {
                    ruleset = ruleset.Add(MethodRule, methodRule.Value);
                }

                // The operator and the null comparison are each known to one rule, so they show its real setting.
                Diagnostic[] reported = Analyze(
                    "new[] { left == right, string.Equals(left, null), left.StartsWith(right) }",
                    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                        .WithSpecificDiagnosticOptions(ruleset)
                        .WithSyntaxTreeOptionsProvider(
                            new ConfigFile(equalityConfig, methodConfig, forOneFile)
                        )
                );
                string settingsText =
                    $"ruleset {equalityRule}/{methodRule}, config {equalityConfig}/{methodConfig}";
                Diagnostic[] own = reported
                    .Where(item => !TextOf(item).StartsWith("left.", StringComparison.Ordinal))
                    .ToArray();
                Diagnostic[] shared = reported.Except(own).ToArray();
                Assert.AreEqual(Math.Min(own.Length, 1), shared.Length, settingsText);
                if (shared.Length != 0)
                {
                    Assert.AreEqual(
                        own.Max(item => item.Severity),
                        shared[0].Severity,
                        settingsText
                    );
                }
            }
        }

        [TestCase(EqualityRule, MethodRule)]
        [TestCase(MethodRule, EqualityRule)]
        public void AFileSettingOverridesADefaultInTheRuleset(string strict, string weak)
        {
            bool isEqualityStrict = string.Equals(strict, EqualityRule, StringComparison.Ordinal);
            AssertReportedOnce(
                Analyze(
                    "left.StartsWith(right)",
                    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                        .WithSpecificDiagnosticOptions(
                            ImmutableDictionary<string, ReportDiagnostic>
                                .Empty.Add(strict, ReportDiagnostic.Default)
                                .Add(weak, ReportDiagnostic.Hidden)
                        )
                        .WithSyntaxTreeOptionsProvider(
                            new ConfigFile(
                                isEqualityStrict ? ReportDiagnostic.Error : null,
                                isEqualityStrict ? null : ReportDiagnostic.Error,
                                forOneFile: true
                            )
                        )
                ),
                strict
            );
        }

        [TestCase("WUH018", "WUH030")]
        [TestCase("WUH030", "WUH018")]
        public void ACallWhoseRuleIsDisabledInSourceIsStillReportedByTheOther(
            string disabled,
            string expected
        )
        {
            AssertReportedOnce(
                Analyze(
                    $"\n#pragma warning disable {disabled}\nleft.StartsWith(right)\n#pragma warning restore {disabled}\n",
                    ReportDiagnostic.Warn,
                    ReportDiagnostic.Warn
                ),
                expected
            );
        }

        private sealed class ConfigFile : SyntaxTreeOptionsProvider
        {
            private readonly ReportDiagnostic? _equalityRule;
            private readonly ReportDiagnostic? _methodRule;
            private readonly bool _forOneFile;

            internal ConfigFile(
                ReportDiagnostic? equalityRule,
                ReportDiagnostic? methodRule,
                bool forOneFile
            )
            {
                _equalityRule = equalityRule;
                _methodRule = methodRule;
                _forOneFile = forOneFile;
            }

            public override GeneratedKind IsGenerated(
                SyntaxTree tree,
                CancellationToken cancellationToken
            )
            {
                return GeneratedKind.Unknown;
            }

            public override bool TryGetDiagnosticValue(
                SyntaxTree tree,
                string diagnosticId,
                CancellationToken cancellationToken,
                out ReportDiagnostic severity
            )
            {
                return TryGet(diagnosticId, _forOneFile, out severity);
            }

            public override bool TryGetGlobalDiagnosticValue(
                string diagnosticId,
                CancellationToken cancellationToken,
                out ReportDiagnostic severity
            )
            {
                return TryGet(diagnosticId, !_forOneFile, out severity);
            }

            private bool TryGet(string diagnosticId, bool asked, out ReportDiagnostic severity)
            {
                ReportDiagnostic? setting =
                    string.Equals(diagnosticId, MethodRule, StringComparison.Ordinal) ? _methodRule
                    : string.Equals(diagnosticId, EqualityRule, StringComparison.Ordinal)
                        ? _equalityRule
                    : null;
                severity = setting ?? ReportDiagnostic.Default;
                return asked && setting.HasValue;
            }
        }
    }
}
