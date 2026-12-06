"use strict";

// cspell:ignore ine cne

const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const { spawnSync } = require("node:child_process");

const workflow = fs
  .readFileSync(path.join(__dirname, "../../.github/workflows/unity-tests.yml"), "utf8")
  .replace(/\r\n/g, "\n");
const directOption = workflow.match(
  /^      native-build-direct-control:\n((?:        [^\n]*\n|\n)+)/m
)?.[1];
assert.ok(directOption, "Manual Direct build control input must exist");
assert.match(directOption, /^        default: false$/m);
assert.match(directOption, /^        type: boolean$/m);
const heapOption = workflow.match(
  /^      native-debugger-standard-heap:\n((?:        [^\n]*\n|\n)+)/m
)?.[1];
assert.ok(heapOption, "Manual standard heap control input must exist");
assert.match(heapOption, /^        default: false$/m);
assert.match(heapOption, /^        type: boolean$/m);
const option = workflow.match(/^      acceptance:\n((?:        [^\n]*\n|\n)+)/m)?.[1];
assert.ok(option, "Manual acceptance input must exist");
assert.match(option, /^        required: false$/m);
assert.match(option, /^        default: "none"$/m);
assert.match(option, /^        type: choice$/m);
assert.deepEqual(
  [...option.matchAll(/^          - (\w+)$/gm)].map((match) => match[1]),
  ["none", "sentinel", "intmap", "serialization", "nullableconsumer", "borrowed", "wproto", "all"]
);
const job = workflow.match(/^  unity-tests:\n([\s\S]*?)(?=^  [\w-]+:\n)/m)?.[1];
assert.ok(job, "Default licensed job must exist");
const steps = job.split(/(?=^      - name:)/m);
function named(name) {
  const matches = steps.filter((step) => step.startsWith(`      - name: ${name}\n`));
  assert.equal(matches.length, 1, `Exactly one ${name} step required`);
  return matches[0];
}
function identified(id) {
  const matches = steps.filter((step) => new RegExp(`^        id: ${id}$`, "m").test(step));
  assert.equal(matches.length, 1, `Exactly one ${id} step required`);
  return matches[0];
}
function expression(text) {
  const body = text.match(/\$\{\{\s*([\s\S]*?)\s*\}\}/)?.[1] ?? text.trim();
  assert.ok(body, "GitHub expression required");
  const evaluate = new Function(
    "github",
    "inputs",
    "steps",
    "needs",
    "matrix",
    "always",
    "cancelled",
    "success",
    "failure",
    "contains",
    "fromJSON",
    "format",
    `return (${body.replace(/\.([A-Za-z_][A-Za-z0-9_]*-[A-Za-z0-9_-]+)/g, '["$1"]')});`
  );
  return (context) =>
    evaluate(
      context.github,
      { "native-readback-build-receipt-sha256": "", ...context.inputs },
      context.steps,
      context.needs,
      context.matrix,
      () => true,
      () => context.cancelled,
      () => context.success,
      () => context.failure,
      (values, value) => values.includes(value),
      JSON.parse,
      (template, ...values) => template.replace(/\{(\d+)\}/g, (_, index) => values[Number(index)])
    );
}
function predicate(step) {
  // Long conditions are wrapped in the repo's folded `if: >-` style; keep the
  // extraction aligned with the diagnostic sweep below.
  const line = step
    .match(/^        if: ([^\n]*(?:\n          [^\n]*)*)/m)?.[1]
    ?.replace(/^(?:>-?|\|-?)\s*/, "")
    .trim();
  assert.ok(line, "Explicit acceptance predicate required");
  assert.match(
    line,
    /always\(\)|cancelled\(\)/,
    "Prior failed steps must not silently suppress required evidence"
  );
  return expression(line);
}

const run = identified("run_acceptance");
const acceptanceNode = identified("acceptance_node");
assert.ok(steps.indexOf(acceptanceNode) < steps.indexOf(run));
assert.match(acceptanceNode, /uses: actions\/setup-node@949feb2413d6458794dcd2491c4babbbce0c15c1/);
assert.match(acceptanceNode, /node-version: "22\.23\.4"/);
assert.doesNotMatch(acceptanceNode, /continue-on-error: true/);
assert.match(run, /timeout-minutes: \$\{\{ inputs\.acceptance == 'wproto' && 150 \|\| 120 \}\}/);
const diagnostics = workflow.match(/^      intmap-diagnostics:\n((?:        [^\n]*\n|\n)+)/m)?.[1];
assert.ok(diagnostics, "Manual diagnostic input must exist");
assert.match(diagnostics, /^        default: false$/m);
assert.match(diagnostics, /^        type: boolean$/m);
const diagnosticEnvironment = run.match(/^          UH_PERF_DIAGNOSTICS: (.+)$/m)?.[1];
assert.ok(diagnosticEnvironment, "Diagnostic mode must be scoped to the additional player");
assert.equal((workflow.match(/UH_PERF_DIAGNOSTICS:/g) || []).length, 1);
const diagnosticMode = expression(diagnosticEnvironment);
let diagnosticControls = 0;
for (const event of ["pull_request", "push", "workflow_dispatch"]) {
  for (const acceptance of [
    "none",
    "sentinel",
    "intmap",
    "serialization",
    "nullableconsumer",
    "borrowed",
    "wproto",
    "all"
  ]) {
    for (const requested of [undefined, false, true]) {
      assert.equal(
        diagnosticMode({
          github: { event_name: event },
          inputs: { acceptance, "intmap-diagnostics": requested }
        }),
        event === "workflow_dispatch" && acceptance === "intmap" && requested === true ? "1" : ""
      );
      diagnosticControls++;
    }
  }
}
const verify = identified("verify_acceptance");
const redact = identified("redact_acceptance");
const reverify = identified("reverify_wproto_acceptance");
const upload = identified("upload_acceptance");
const uploadPaths = upload
  .match(/^          path: \|\n((?:            [^\n]*\n)+)/m)?.[1]
  ?.trim()
  .split("\n")
  .map((line) => line.trim());
assert.equal(
  uploadPaths?.length,
  2,
  "Acceptance upload requires its directory and conditional summary exclusion"
);
assert.equal(uploadPaths[0], ".artifacts/unity/${{ matrix.unity-version }}-acceptance");
assert.match(upload, /^          name: unity-\$\{\{ matrix\.unity-version \}\}-acceptance$/m);
const summaryExclusion = expression(uploadPaths[1]);
const gate = named("Require requested native acceptance");
const selectedSteps = [run, verify, redact, reverify, upload, gate];
const predicates = selectedSteps.map(predicate);
let controls = diagnosticControls;
for (const event of ["pull_request", "push", "schedule", "workflow_dispatch"]) {
  for (const acceptance of [
    "",
    "none",
    "sentinel",
    "intmap",
    "serialization",
    "nullableconsumer",
    "borrowed",
    "wproto",
    "all"
  ]) {
    for (const unityVersion of ["2021.3.45f1", "2022.3.45f1", "6000.5.2f1", "6000.6.0f1"]) {
      for (const cancelled of [false, true]) {
        for (const acquired of ["true", "false", ""]) {
          for (const { redaction, reverification } of ["success", "failure", "skipped"].flatMap(
            (redaction) =>
              ["success", "failure", "skipped", "cancelled", ""].map((reverification) => ({
                redaction,
                reverification
              }))
          )) {
            const context = {
              github: { event_name: event },
              inputs: { acceptance },
              // Acceptance runs once in each selected version job after its
              // standard modes; the editor gate verifies StandaloneWindowsIl2Cpp.
              matrix: { "unity-version": unityVersion },
              cancelled,
              success: false,
              steps: {
                checkout: { outcome: "success" },
                acceptance_node: { outcome: "success" },
                unity_lock: { outputs: { acquired } },
                redact_acceptance: { outcome: redaction },
                reverify_wproto_acceptance: { outcome: reverification }
              }
            };
            const requested =
              event === "workflow_dispatch" &&
              [
                "sentinel",
                "intmap",
                "serialization",
                "nullableconsumer",
                "borrowed",
                "wproto",
                "all"
              ].includes(acceptance) &&
              (!["nullableconsumer", "wproto"].includes(acceptance) ||
                ["2021.3.45f1", "6000.6.0f1"].includes(unityVersion));
            const expected = [
              requested && !cancelled && acquired === "true",
              requested && !cancelled,
              requested,
              requested && acceptance === "wproto" && !cancelled && redaction === "success",
              requested && redaction === "success",
              requested && !cancelled
            ];
            assert.equal(
              Boolean(predicate(acceptanceNode)(context)),
              requested && acceptance === "wproto" && !cancelled && acquired === "true"
            );
            for (const outcome of ["failure", "skipped", "cancelled"]) {
              const failedSetup = {
                ...context,
                steps: { ...context.steps, acceptance_node: { outcome } }
              };
              assert.equal(
                Boolean(predicate(run)(failedSetup)),
                expected[0] && acceptance !== "wproto"
              );
            }
            predicates.forEach((test, index) =>
              assert.equal(
                Boolean(test(context)),
                expected[index],
                `Wrong predicate for ${["run", "verify", "redact", "reverify", "upload", "gate"][index]}: ${JSON.stringify(context)}`
              )
            );
            assert.equal(
              summaryExclusion(context),
              acceptance === "wproto" && reverification !== "success"
                ? "!**/corpus-summary.json"
                : "",
              `Wrong rejected-capture summary exclusion: ${JSON.stringify(context)}`
            );
            controls += predicates.length + 5;
          }
        }
      }
    }
  }
}

// Every version job can execute standalone coverage, so the profile is a
// bounded literal and verifies the IL2CPP module once before all selected modes.
assert.match(
  named("Require manually installed Unity editor"),
  /^          provisioning-profile: StandaloneWindowsIl2Cpp$/m
);
controls++;

// Standalone coverage must be selected whenever acceptance is requested.
assert.match(
  workflow,
  /INPUT_ACCEPTANCE: \$\{\{ inputs\.acceptance \}\}/,
  "Dispatch acceptance must feed the Unity matrix resolver"
);
const { resolveTestMatrix } = require("../unity/resolve-test-matrix.js");
assert.deepEqual(resolveTestMatrix(["2022.3.45f1"], "", "all", "none")["test-modes"], [
  "editmode",
  "playmode",
  "standalone"
]);
assert.deepEqual(resolveTestMatrix(["2022.3.45f1"], "", "editmode", "sentinel")["test-modes"], [
  "editmode",
  "standalone"
]);
assert.deepEqual(resolveTestMatrix(["2022.3.45f1"], "", "playmode", "intmap")["test-modes"], [
  "playmode",
  "standalone"
]);
controls += 3;

assert.ok(
  job.indexOf(identified("unity_lock")) < job.indexOf(run),
  "Acceptance requires the existing lease"
);
assert.ok(
  job.indexOf(identified("run_standalone")) < job.indexOf(run),
  "Acceptance must retain standard correctness attempts"
);
assert.ok(
  job.indexOf(run) < job.indexOf(identified("return_unity_license")),
  "Acceptance must finish before returning its license"
);
assert.equal(
  (job.match(/\.github\/actions\/acquire-build-lock@/g) || []).length,
  1,
  "No second lease acquisition"
);
assert.ok(run.includes('UH_CENTRAL_LICENSE_RETURN: "true"'));
assert.ok(run.includes("UH_ACCEPTANCE: ${{ inputs.acceptance }}"));
assert.ok(verify.includes("UH_ACCEPTANCE: ${{ inputs.acceptance }}"));
assert.ok(run.includes("./scripts/unity/run-acceptance.ps1"));
assert.ok(verify.includes("./scripts/unity/verify-acceptance.ps1"));
assert.ok(run.includes("UNITY_EDITOR_PATH: ${{ steps.ensure_unity_editor.outputs.editor-path }}"));
for (const step of [run, verify, redact, upload]) {
  assert.match(step, /continue-on-error: true/);
}
assert.doesNotMatch(gate, /continue-on-error:/);
assert.match(upload, /if-no-files-found: error/);
assert.ok(job.indexOf(redact) < job.indexOf(reverify));
assert.ok(job.indexOf(reverify) < job.indexOf(upload));
assert.ok(reverify.includes("./scripts/unity/verify-acceptance.ps1"));
assert.ok(reverify.includes("-Acceptance 'wproto'"));
assert.match(reverify, /timeout-minutes: 5/);
const nodeSetup = named("Setup Node.js for native acceptance verification");
assert.ok(
  job.indexOf(nodeSetup) < job.indexOf(verify),
  "Node must be installed before the raw evidence verifier"
);
assert.match(nodeSetup, /if:.*always\(\)/);
assert.match(nodeSetup, /uses: actions\/setup-node@/);
for (const [phase, id] of [
  ["RUN", "run_acceptance"],
  ["VERIFY", "verify_acceptance"],
  ["REDACT", "redact_acceptance"],
  ["REVERIFY", "reverify_wproto_acceptance"],
  ["UPLOAD", "upload_acceptance"]
]) {
  assert.ok(
    gate.includes(`ACCEPTANCE_${phase}: \${{ steps.${id}.outcome }}`),
    `Gate must inspect raw ${phase} outcome`
  );
}
const body = gate
  .match(/^        run: \|\n((?:          [^\n]*\n|\n)+)/m)?.[1]
  ?.replace(/^ {10}/gm, "");
assert.ok(body, "Executable outcome gate required");
const gateCases = [
  {
    acceptance: "intmap",
    reverification: "skipped",
    outcomes: ["success", "success", "success", "success"],
    reject: false
  }
];
for (const reverification of ["success", "failure", "cancelled", "skipped", "", "unknown"]) {
  gateCases.push({
    acceptance: "wproto",
    reverification,
    outcomes: ["success", "success", "success", "success"],
    reject: reverification !== "success"
  });
}
for (let stage = 0; stage < 4; stage++) {
  for (const failure of ["failure", "cancelled", "skipped", "", "unknown"]) {
    const outcomes = ["success", "success", "success", "success"];
    outcomes[stage] = failure;
    gateCases.push({ acceptance: "intmap", reverification: "skipped", outcomes, reject: true });
  }
}
const result = spawnSync(
  "pwsh",
  [
    "-NoProfile",
    "-NonInteractive",
    "-Command",
    `
$ErrorActionPreference = 'Stop'
$gate = [scriptblock]::Create([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($env:ACCEPTANCE_GATE_BODY)))
foreach ($case in ($env:ACCEPTANCE_GATE_CASES | ConvertFrom-Json)) {
    [Environment]::SetEnvironmentVariable('UH_ACCEPTANCE', $case.acceptance, 'Process')
    [Environment]::SetEnvironmentVariable('ACCEPTANCE_REVERIFY', $case.reverification, 'Process')
    $stages = @('RUN', 'VERIFY', 'REDACT', 'UPLOAD')
    for ($index = 0; $index -lt $stages.Count; $index++) {
        [Environment]::SetEnvironmentVariable('ACCEPTANCE_' + $stages[$index], $case.outcomes[$index], 'Process')
    }
    $rejected = $false
    try { & $gate } catch { $rejected = $true }
    if ($rejected -ne $case.reject) { throw "Wrong acceptance gate verdict: $($case.outcomes -join ',')" }
}
`
  ],
  {
    encoding: "utf8",
    env: {
      ...process.env,
      ACCEPTANCE_GATE_BODY: Buffer.from(body).toString("base64"),
      ACCEPTANCE_GATE_CASES: JSON.stringify(gateCases)
    }
  }
);
assert.ifError(result.error);
assert.equal(result.status, 0, result.stdout + result.stderr);
controls += gateCases.length;
const workflowDirectory = path.join(__dirname, "../../.github/workflows");
let diagnosticSubjects = 0;
let declaredDiagnostics = 0;
for (const file of fs.readdirSync(workflowDirectory).filter((name) => /\.ya?ml$/.test(name))) {
  const source = fs.readFileSync(path.join(workflowDirectory, file), "utf8").replace(/\r\n/g, "\n");
  declaredDiagnostics += [
    ...source.matchAll(
      /^        uses: \.\/\.github\/actions\/(dump-unity-log-tail|redact-unity-artifacts)$/gm
    )
  ].length;
  for (const match of source.matchAll(/^  ([\w-]+):\n([\s\S]*?)(?=^  [\w-]+:\n|(?![\s\S]))/gm)) {
    const jobSteps = match[2].split(/(?=^      - name:)/m);
    const checkout = jobSteps.filter((step) => /^        uses: actions\/checkout@/m.test(step));
    for (const step of jobSteps) {
      const action = step.match(
        /^        uses: \.\/\.github\/actions\/(dump-unity-log-tail|redact-unity-artifacts)$/m
      )?.[1];
      if (!action) continue;
      const condition = step
        .match(/^        if: ([^\n]*(?:\n          [^\n]*)*)/m)?.[1]
        .replace(/^(?:>-?|\|-?)\s*/, "")
        .trim();
      assert.ok(condition, `${file}/${match[1]} diagnostic predicate missing`);
      const evaluate = expression(condition);
      for (const checkoutOutcome of ["skipped", "failure", "cancelled", "success"]) {
        for (const status of ["success", "failure", "cancelled"]) {
          const context = {
            github: { event_name: "workflow_dispatch" },
            inputs: { acceptance: "all", "latest-mode-scheduling": "combined" },
            needs: {
              "matrix-config": {
                outputs: {
                  "test-modes": '["editmode","playmode","standalone"]',
                  "combine-variants": "true"
                }
              }
            },
            matrix: { "unity-version": "6000.6.0f1" },
            success: status === "success",
            failure: status === "failure",
            cancelled: status === "cancelled",
            steps: new Proxy(
              {},
              {
                get: (_, id) => ({
                  outcome: id === "checkout" ? checkoutOutcome : status,
                  outputs: { st_editmode: status, st_playmode: status, st_standalone: status }
                })
              }
            )
          };
          const optionalAcceptance = /^        id: redact_acceptance$/m.test(step);
          const acceptanceAvailable = /^      acceptance:$/m.test(source);
          const expected =
            checkoutOutcome === "success" &&
            (!optionalAcceptance || acceptanceAvailable) &&
            (action === "redact-unity-artifacts" || status !== "success");
          assert.equal(
            Boolean(evaluate(context)),
            expected,
            `${file}/${match[1]}/${action}: checkout=${checkoutOutcome}, job=${status}`
          );
          controls++;
        }
      }
      assert.equal(checkout.length, 1, `${file}/${match[1]} needs one current-job checkout`);
      assert.match(checkout[0], /^        id: checkout$/m);
      assert.ok(jobSteps.indexOf(checkout[0]) < jobSteps.indexOf(step));
      diagnosticSubjects++;
    }
  }
}
assert.equal(
  diagnosticSubjects,
  declaredDiagnostics,
  "Every declared diagnostic action must be exercised"
);
assert.ok(
  diagnosticSubjects >= 15,
  "The sweep must include all existing local diagnostic/redaction actions"
);
console.log(`${diagnosticSubjects} local action checkout dependencies checked.`);
console.log(
  `${controls} optional acceptance workflow predicate, provisioning and outcome controls passed.`
);

const onlyRun = identified("run_proto_only");
const onlyVerify = identified("verify_proto_only");
const onlyRedact = identified("redact_proto_only");
const onlyUpload = identified("upload_proto_only");
const onlyGate = named("Require WProto-only Standalone acceptance");
const onlyPredicates = [onlyRun, onlyVerify, onlyRedact, onlyUpload, onlyGate].map(predicate);
let onlyControls = 0;
for (const modes of [
  ["editmode"],
  ["playmode"],
  ["standalone"],
  ["editmode", "playmode", "standalone"]
]) {
  for (const cancelled of [false, true]) {
    for (const acquired of ["true", "false"]) {
      for (const head of ["success", "failure"]) {
        for (const runOutcome of ["success", "failure", "skipped", "cancelled"]) {
          for (const redaction of ["success", "failure"]) {
            const context = {
              cancelled,
              needs: {
                "matrix-config": {
                  outputs: { "test-modes": JSON.stringify(modes) }
                }
              },
              steps: {
                checkout: { outcome: "success" },
                unity_lock: { outputs: { acquired } },
                proto_only_head: { outcome: head },
                run_proto_only: { outcome: runOutcome },
                redact_proto_only: { outcome: redaction }
              }
            };
            const requested = modes.includes("standalone");
            assert.deepEqual(
              onlyPredicates.map((test) => test(context)),
              [
                requested && !cancelled && acquired === "true" && head === "success",
                requested && !cancelled && runOutcome !== "skipped",
                requested,
                requested && redaction === "success",
                requested && !cancelled
              ]
            );
            onlyControls++;
          }
        }
      }
    }
  }
}
assert.match(onlyRun, /-ProjectScope 'proto-only'/);
assert.match(onlyRun, /-AdditionalScriptingDefines WALLSTOP_PROTO_ONLY/);
assert.match(onlyRun, /-AssemblyNames 'WallstopStudios\.UnityHelpers\.Tests\.ProtoOnly'/);
assert.match(onlyRun, /-ReleasePlayerBuild/);
assert.match(onlyRun, /-ManagedStrippingLevel 'High'/);
assert.match(onlyRun, /-Il2CppCompilerConfiguration 'Release'/);
assert.match(
  onlyVerify,
  /required-test-name: WallstopStudios\.UnityHelpers\.Tests\.Serialization\.WProtoOnlyModeTests\.MissingFormatterCannotReachTheLegacyBackend/
);
assert.match(onlyUpload, /if-no-files-found: error/);
assert.match(
  onlyGate,
  /run: uv run --quiet --project scripts\/python~ --locked --no-dev python scripts\/unity\/assert_test_mode_outcomes\.py/
);
for (const mode of ["EDITMODE", "PLAYMODE"]) {
  for (const stage of ["RUN", "VERIFY", "REDACT", "UPLOAD"]) {
    assert.match(onlyGate, new RegExp(`^          ${mode}_${stage}: "skipped"$`, "m"));
  }
}
for (const stage of ["RUN", "VERIFY", "REDACT", "UPLOAD"]) {
  assert.match(
    onlyGate,
    new RegExp(
      `^          STANDALONE_${stage}: \\$\\{\\{ steps\\.\\w+_proto_only\\.outcome \\}\\}$`,
      "m"
    )
  );
}
console.log(`${onlyControls} WProto-only player workflow controls passed.`);

const readbackOriginalJobPredicates = {
  "matrix-config":
    "(github.event_name != 'pull_request' ||\n          github.event.pull_request.head.repo.full_name == github.repository) &&\n        (github.event_name != 'push' || github.ref_protected)",
  "runner-preflight":
    "github.event.pull_request.user.login != 'dependabot[bot]' && (github.event_name != 'pull_request' || github.event.pull_request.head.repo.full_name == github.repository)",
  "unity-tests":
    "!cancelled() &&\n        (github.event_name != 'pull_request' ||\n          github.event.pull_request.head.repo.full_name == github.repository) &&\n        (github.event_name != 'push' || github.ref_protected) &&\n        needs.matrix-config.result == 'success' &&\n        needs.runner-preflight.result == 'success' &&\n        needs.matrix-config.outputs.test-modes != '[]' &&\n        needs.matrix-config.outputs.superseded != 'true'",
  "unity-tests-single-threaded":
    "!cancelled() &&\n        (github.event_name == 'workflow_dispatch' || (github.event_name == 'push' && github.ref_protected)) &&\n        (github.event_name != 'pull_request' ||\n          github.event.pull_request.head.repo.full_name == github.repository) &&\n        (github.event_name != 'push' || github.ref_protected) &&\n        needs.matrix-config.outputs.combine-variants != 'true' &&\n        needs.matrix-config.result == 'success' &&\n        needs.runner-preflight.result == 'success' &&\n        needs.matrix-config.outputs.superseded != 'true'",
  "unitypackage-smoke":
    "!cancelled() &&\n        (github.event_name != 'pull_request' ||\n          github.event.pull_request.head.repo.full_name == github.repository) &&\n        (github.event_name != 'push' || github.ref_protected) &&\n        needs.matrix-config.result == 'success' &&\n        needs.runner-preflight.result == 'success' &&\n        needs.matrix-config.outputs.superseded != 'true'",
  "unity-tests-aggregate": "always()",
  "unity-tests-single-threaded-aggregate": "always()",
  "unitypackage-smoke-aggregate": "always()",
  "unity-ci-success": "always()"
};

const historicalJob = workflow.match(
  /^  native-historical-readback:\n([\s\S]*?)(?=^  [\w-]+:\n)/m
)?.[1];
assert.ok(historicalJob);
assert.match(historicalJob, /^    needs: runner-preflight$/m);
const historicalRunsOn = expression(historicalJob.match(/^    runs-on: (.+)$/m)?.[1]);
for (const buildHash of ["", "a".repeat(64)]) {
  assert.deepEqual(
    historicalRunsOn({ inputs: { "native-readback-build-receipt-sha256": buildHash } }),
    ["self-hosted", "Windows", "RAM-64GB", buildHash ? "DAD-MACHINE" : "fast"]
  );
}
assert.match(historicalJob, /^      actions: read$/m);
assert.match(historicalJob, /^      contents: read$/m);
assert.doesNotMatch(
  historicalJob,
  /UNITY_SERIAL|UNITY_EMAIL|UNITY_PASSWORD|ensure-unity-editor|run-ci-tests\.ps1|run-acceptance\.ps1|-EditorPath|-ProjectPath|CompareLoaderSnaps/
);
const readbackOption = workflow.match(
  /^      native-readback-run-id:\n((?:        [^\n]*\n|\n)+)/m
)?.[1];
assert.match(readbackOption, /^        default: ""$/m);
assert.match(readbackOption, /^        type: string$/m);
assert.ok(
  [...workflow.slice(0, workflow.indexOf("\npermissions:")).matchAll(/^      [\w-]+:\n/gm)]
    .length <= 25
);
function jobGate(block) {
  return expression(block.match(/^    if: (?:>-\n\s*)?\$\{\{([\s\S]*?)\}\}/m)?.[1]);
}
let readbackJobControls = 0;
for (const event of ["push", "pull_request", "workflow_dispatch"]) {
  for (const request of ["", "39132725629"]) {
    for (const cancelled of [false, true]) {
      for (const fork of [false, true]) {
        for (const protectedRef of [false, true]) {
          for (const result of ["success", "failure", "skipped"]) {
            const context = {
              github: {
                event_name: event,
                repository: "Org/Repo",
                ref_protected: protectedRef,
                ref: "refs/heads/feature",
                sha: "abc",
                run_id: "100",
                workflow: "Unity Tests",
                event: {
                  pull_request: {
                    number: 42,
                    head: { repo: { full_name: fork ? "Other/Repo" : "Org/Repo" } },
                    user: { login: "developer" }
                  }
                }
              },
              inputs: { "native-readback-run-id": request },
              cancelled,
              steps: {},
              needs: {
                "matrix-config": {
                  result,
                  outputs: { "test-modes": '["standalone"]', superseded: "false" }
                },
                "runner-preflight": { result }
              }
            };
            const requested = event === "workflow_dispatch" && request !== "";
            for (const [name, previous] of Object.entries(readbackOriginalJobPredicates)) {
              const block = workflow.match(
                new RegExp(`^  ${name}:\\n([\\s\\S]*?)(?=^  [\\w-]+:\\n|(?![\\s\\S]))`, "m")
              )?.[1];
              assert.ok(block, name);
              const expected =
                Boolean(expression(previous)(context)) &&
                (name === "runner-preflight" ||
                  name === "unity-tests-single-threaded-aggregate" ||
                  !requested);
              assert.equal(
                Boolean(jobGate(block)(context)),
                expected,
                `${name} preserves its prior predicate outside explicit readback`
              );
            }
            assert.equal(
              Boolean(jobGate(historicalJob)(context)),
              requested && !cancelled && result === "success"
            );
            readbackJobControls++;
          }
        }
      }
    }
  }
}
function foldedGroup(block, indentation) {
  const header = " ".repeat(indentation) + "group: >-\n";
  const start = block.indexOf(header);
  assert.ok(start >= 0, "Concurrency group uses a folded scalar");
  const prefix = " ".repeat(indentation + 2);
  const lines = block.slice(start + header.length).split("\n");
  const content = [];
  for (const line of lines) {
    if (!line.startsWith(prefix)) break;
    assert.ok(
      line.length > prefix.length && line[prefix.length] !== " ",
      "Folded group has no blank or extra-indented lines"
    );
    content.push(line.slice(prefix.length));
  }
  assert.ok(content.length > 1);
  return content.join(" ");
}
const concurrencyGroup = foldedGroup(workflow, 2);
function renderGroup(template, context) {
  return template.replace(/\$\{\{([\s\S]*?)\}\}/g, (_, value) => expression(value)(context));
}
const groupContext = {
  github: {
    event_name: "workflow_dispatch",
    sha: "abc",
    ref: "refs/heads/feature",
    run_id: "100",
    event: { pull_request: {} }
  },
  inputs: { "native-readback-run-id": "" }
};
const ordinaryGroup = renderGroup(concurrencyGroup, groupContext);
assert.equal(ordinaryGroup, "unity-tests-refs/heads/feature");
groupContext.inputs["native-readback-run-id"] = "39132725629";
const firstReadbackGroup = renderGroup(concurrencyGroup, groupContext);
groupContext.github.run_id = "101";
assert.notEqual(firstReadbackGroup, ordinaryGroup);
assert.notEqual(renderGroup(concurrencyGroup, groupContext), firstReadbackGroup);
const historicalSteps = historicalJob.split(/(?=^      - name:)/m);
function historicalStep(name) {
  const matches = historicalSteps.filter((step) => step.startsWith(`      - name: ${name}\n`));
  assert.equal(matches.length, 1);
  return matches[0];
}
for (const [name, id] of [
  ["Download original latest acceptance evidence", "acceptance-id"],
  ["Download original latest standalone evidence", "standalone-id"]
]) {
  const step = historicalStep(name);
  assert.match(step, /actions\/download-artifact@9000827ccba6bdab643e8b6fd33ac0654aef8333/);
  assert.match(step, /repository: \$\{\{ github.repository \}\}/);
  assert.match(step, /run-id: \$\{\{ inputs.native-readback-run-id \}\}/);
  assert.ok(step.includes("artifact-ids: ${{ steps.readback_selection.outputs." + id + " }}"));
  assert.doesNotMatch(step, /^          (?:name|pattern):/m);
  assert.equal(
    predicate(step)({ cancelled: false, steps: { readback_selection: { outcome: "success" } } }),
    true
  );
  assert.equal(
    predicate(step)({ cancelled: false, steps: { readback_selection: { outcome: "failure" } } }),
    false
  );
}
const uploadHistorical = historicalStep("Upload historical readback diagnostics");
for (const outcome of ["success", "failure", "skipped", "cancelled"]) {
  for (const redaction of ["success", "failure", "skipped"]) {
    assert.equal(
      predicate(uploadHistorical)({
        steps: {
          redact_native_readback: { outcome: redaction },
          readback_standalone_input: { outcome }
        }
      }),
      redaction === "success"
    );
  }
}
assert.match(uploadHistorical, /path: .artifacts\/native-readback\/output/);
assert.match(
  historicalStep("Read historical standalone process and package sources"),
  /-TestFrameworkLogPath '.artifacts\/native-readback\/input\/standalone\/unity.log'/
);
assert.match(
  historicalStep("Resolve exact historical artifact identities"),
  /-SourceRunId \$env:UH_READBACK_RUN_ID -Repository \$env:UH_READBACK_REPOSITORY/
);
const preflightBlock = workflow.match(/^  runner-preflight:\n([\s\S]*?)(?=^  [\w-]+:\n)/m)?.[1];
const genericUnityLabels = ["self-hosted", "Windows", "RAM-64GB"];
const fastUnityLabels = [...genericUnityLabels, "fast"];
function labelSetsExpression(block) {
  const text = block
    .match(/^          required-label-sets: ([^\n]*(?:\n            [^\n]*)*)/m)?.[1]
    ?.replace(/^>-\s*/, "");
  assert.ok(text, "Runner preflight must declare required-label-sets");
  return expression(text);
}
// Pull requests also require the fast set because the selected-modes job asks
// for it on that event only; readback dispatches keep their single exact set.
function expectedLabelSets(event, request, buildHash) {
  return [
    [
      ...genericUnityLabels,
      ...(event === "workflow_dispatch" && request !== ""
        ? [buildHash ? "DAD-MACHINE" : "fast"]
        : [])
    ],
    ...(event === "pull_request" ? [fastUnityLabels] : [])
  ];
}
const labelEvents = ["push", "pull_request", "workflow_dispatch", "schedule"];
function preflightLabelsHold(block) {
  try {
    const labelSets = labelSetsExpression(block);
    let checked = 0;
    for (const event of labelEvents) {
      for (const request of ["", "39132725629"]) {
        for (const buildHash of ["", "a".repeat(64)]) {
          assert.deepEqual(
            JSON.parse(
              labelSets({
                github: { event_name: event },
                inputs: {
                  "native-readback-run-id": request,
                  "native-readback-build-receipt-sha256": buildHash
                }
              })
            ),
            expectedLabelSets(event, request, buildHash)
          );
          checked++;
        }
      }
    }
    return checked;
  } catch {
    return 0;
  }
}
const preflightLabelCases = preflightLabelsHold(preflightBlock);
assert.equal(preflightLabelCases, labelEvents.length * 4, "Runner preflight label sets drifted");
readbackJobControls += preflightLabelCases;
const requiredLabels = labelSetsExpression(preflightBlock);
const registeredWindowsRunners = [
  { name: "DAD-MACHINE", labels: ["self-hosted", "X64", "Windows", "RAM-64GB"] },
  { name: "ELI-MACHINE", labels: ["self-hosted", "X64", "Windows", "RAM-64GB", "fast"] }
];
const historicalLabels = JSON.parse(
  requiredLabels({
    github: { event_name: "workflow_dispatch" },
    inputs: { "native-readback-run-id": "39132725629" }
  })
)[0];
assert.deepEqual(
  registeredWindowsRunners
    .filter((runner) => historicalLabels.every((label) => runner.labels.includes(label)))
    .map((runner) => runner.name),
  ["ELI-MACHINE"]
);
const historicalSelection = historicalStep("Validate historical readback selection");
assert.ok(
  historicalSelection.includes(
    "$expectedMachine = if ($env:UH_BUILD_RECEIPT_SHA256) { 'DAD-MACHINE' } else { 'ELI-MACHINE' }"
  )
);
assert.ok(
  historicalSelection.includes(
    "if ([Environment]::MachineName -cne $expectedMachine) { throw 'Historical readback requires the original machine.' }"
  )
);
const buildLabels = JSON.parse(
  requiredLabels({
    github: { event_name: "workflow_dispatch" },
    inputs: {
      "native-readback-run-id": "39132725629",
      "native-readback-build-receipt-sha256": "a".repeat(64)
    }
  })
)[0];
assert.deepEqual(
  registeredWindowsRunners.filter((runner) =>
    buildLabels.every((label) => runner.labels.includes(label))
  ),
  [],
  "a runner name cannot substitute for its missing DAD scheduling label"
);
function runnersFor(labels) {
  return registeredWindowsRunners
    .filter((runner) => labels.every((label) => runner.labels.includes(label)))
    .map((runner) => runner.name);
}
// Pull-request selected-mode legs run only on the fast runner; every other
// event keeps the generic set so either runner can take the leg.
function selectedModesRunsOnHolds(block, preflight) {
  try {
    const runsOn = block.match(/^    runs-on: (.+)$/gm);
    assert.equal(runsOn?.length, 1);
    const labelsFor = expression(runsOn[0].replace(/^    runs-on: /, ""));
    const labelSets = labelSetsExpression(preflight);
    let checked = 0;
    for (const event of labelEvents) {
      const labels = labelsFor({ github: { event_name: event }, inputs: {} });
      const pullRequest = event === "pull_request";
      assert.deepEqual(labels, pullRequest ? fastUnityLabels : genericUnityLabels);
      assert.deepEqual(
        runnersFor(labels),
        pullRequest ? ["ELI-MACHINE"] : ["DAD-MACHINE", "ELI-MACHINE"]
      );
      const preflighted = JSON.parse(
        labelSets({ github: { event_name: event }, inputs: { "native-readback-run-id": "" } })
      );
      assert.ok(
        preflighted.some((set) => JSON.stringify(set) === JSON.stringify(labels)),
        `Runner preflight must require the ${event} selected-modes label set`
      );
      checked++;
    }
    return checked;
  } catch {
    return 0;
  }
}
let runnerRoutingControls = selectedModesRunsOnHolds(job, preflightBlock);
assert.equal(runnerRoutingControls, labelEvents.length, "Selected-modes runner routing drifted");
for (const name of ["unity-tests-single-threaded", "unitypackage-smoke"]) {
  const block = workflow.match(
    new RegExp(`^  ${name}:\\n([\\s\\S]*?)(?=^  [\\w-]+:\\n)`, "m")
  )?.[1];
  assert.ok(block, `${name} job must exist`);
  assert.deepEqual(
    block.match(/^    runs-on: .+$/gm),
    ["    runs-on: [self-hosted, Windows, RAM-64GB]"],
    `${name} must keep the generic runner labels on every event`
  );
  runnerRoutingControls++;
}
const selectedRunsOn = job.match(/^    runs-on: .+$/m)[0];
for (const [name, from, to] of [
  ["fast label removed on pull requests", `"RAM-64GB","fast"]' ||`, `"RAM-64GB"]' ||`],
  [
    "fast label applied to push",
    "github.event_name == 'pull_request'",
    "github.event_name == 'push'"
  ],
  [
    "inverted pull-request selector",
    "github.event_name == 'pull_request'",
    "github.event_name != 'pull_request'"
  ],
  [
    "fast label applied to every event",
    `|| '["self-hosted","Windows","RAM-64GB"]'`,
    `|| '["self-hosted","Windows","RAM-64GB","fast"]'`
  ],
  ["static generic labels", selectedRunsOn, "    runs-on: [self-hosted, Windows, RAM-64GB]"],
  ["build machine on pull requests", `"RAM-64GB","fast"]' ||`, `"RAM-64GB","DAD-MACHINE"]' ||`]
]) {
  assert.ok(selectedRunsOn.includes(from), `Runner routing mutation lacks its subject: ${name}`);
  assert.equal(
    selectedModesRunsOnHolds(
      job.replace(selectedRunsOn, selectedRunsOn.replaceAll(from, to)),
      preflightBlock
    ),
    0,
    `Runner routing check accepted mutation: ${name}`
  );
  runnerRoutingControls++;
}
const preflightLabelText = preflightBlock.match(
  /^          required-label-sets: [^\n]*(?:\n            [^\n]*)*/m
)[0];
for (const [name, from, to] of [
  ["fast set dropped on pull requests", `,["self-hosted","Windows","RAM-64GB","fast"]'`, `'`],
  [
    "fast set required on push",
    "github.event_name == 'pull_request'",
    "github.event_name == 'push'"
  ],
  ["fast set required on every event", "github.event_name == 'pull_request' && ", ""],
  ["fast set placeholder dropped", "]{1}]", "]]"],
  ["fast label dropped from the pull-request set", `"RAM-64GB","fast"]'`, `"RAM-64GB"]'`],
  ["readback fast label broadened", `|| ',"fast"') || ''`, `|| ',"fast"') || ',"fast"'`]
]) {
  assert.ok(
    preflightLabelText.includes(from),
    `Preflight label mutation lacks its subject: ${name}`
  );
  const mutated = preflightBlock.replace(
    preflightLabelText,
    preflightLabelText.replaceAll(from, to)
  );
  assert.equal(preflightLabelsHold(mutated), 0, `Preflight label check accepted mutation: ${name}`);
  runnerRoutingControls++;
}
assert.equal(
  selectedModesRunsOnHolds(
    job,
    preflightBlock.replace(
      preflightLabelText,
      preflightLabelText.replace(`,["self-hosted","Windows","RAM-64GB","fast"]'`, `'`)
    )
  ),
  0,
  "Selected-modes routing accepted a preflight that no longer requires the fast runner"
);
runnerRoutingControls++;
console.log(`${runnerRoutingControls} selected-modes runner routing controls passed.`);
for (const buildHash of ["", "a".repeat(64)]) {
  for (const [name, allowed] of [
    ["Download original latest acceptance evidence", buildHash === ""],
    ["Download original latest standalone evidence", true]
  ]) {
    assert.equal(
      predicate(historicalStep(name))({
        cancelled: false,
        inputs: { "native-readback-build-receipt-sha256": buildHash },
        steps: { readback_selection: { outcome: "success" } }
      }),
      allowed
    );
    readbackJobControls++;
  }
}
const preflightGroup = foldedGroup(preflightBlock, 6);
groupContext.github.workflow = "Unity Tests";
groupContext.inputs["native-readback-run-id"] = "";
const normalPreflightGroup = renderGroup(preflightGroup, groupContext);
groupContext.inputs["native-readback-run-id"] = "39132725629";
assert.notEqual(renderGroup(preflightGroup, groupContext), normalPreflightGroup);
assert.equal(normalPreflightGroup, "Unity Tests-runner-preflight-refs/heads/feature");
for (const event of ["push", "pull_request", "workflow_dispatch"]) {
  for (const request of ["", "39132725629"]) {
    const context = {
      github: {
        event_name: event,
        workflow: "Unity Tests",
        sha: "source-sha",
        ref: "refs/heads/feature",
        run_id: "456",
        event: { pull_request: event === "pull_request" ? { number: 42 } : {} }
      },
      inputs: { "native-readback-run-id": request }
    };
    const suffix = event === "workflow_dispatch" && request !== "" ? "-native-readback-456" : "";
    assert.equal(
      renderGroup(concurrencyGroup, context),
      "unity-tests-" +
        (event === "push" ? "source-sha" : event === "pull_request" ? "42" : "refs/heads/feature") +
        suffix
    );
    assert.equal(
      renderGroup(preflightGroup, context),
      "Unity Tests-runner-preflight-" +
        (event === "push" ? "source-sha" : "refs/heads/feature") +
        suffix
    );
  }
}
assert.doesNotMatch(historicalJob, /continue-on-error:/);
for (const [name, input, build] of [
  ["Read historical acceptance process evidence", "readback_acceptance_input", false],
  ["Read historical standalone process and package sources", "readback_standalone_input", false],
  ["Read exact historical native Build evidence", "readback_standalone_input", true]
]) {
  const step = historicalStep(name);
  assert.ok(step.includes(`-ExpectedMachine '${build ? "DAD-MACHINE" : "ELI-MACHINE"}'`));
  if (build) {
    assert.ok(step.includes("-ExpectedReceiptSha256 $env:UH_BUILD_RECEIPT_SHA256"));
    assert.ok(
      step.includes(
        "-BuildReceiptPath '.artifacts/native-readback/input/standalone/build-only-diagnostics/wproto/native-build-diagnostics/receipt.json'"
      )
    );
  }
  for (const buildHash of ["", "a".repeat(64)]) {
    for (const cancelled of [false, true]) {
      for (const download of ["success", "failure", "skipped", "cancelled"]) {
        for (const idle of ["success", "failure", "skipped"]) {
          assert.equal(
            predicate(step)({
              cancelled,
              inputs: { "native-readback-build-receipt-sha256": buildHash },
              steps: { [input]: { outcome: download }, readback_host_idle: { outcome: idle } }
            }),
            !cancelled &&
              download === "success" &&
              idle === "success" &&
              build === (buildHash !== "")
          );
          readbackJobControls++;
        }
      }
    }
  }
}
console.log(`${readbackJobControls} historical readback job predicate controls passed.`);

const nativeBuild = identified("native_build_capture");
const nativeBuildPython = identified("native_build_python");
assert.ok(steps.indexOf(acceptanceNode) < steps.indexOf(nativeBuildPython));
assert.ok(steps.indexOf(nativeBuildPython) < steps.indexOf(nativeBuild));
assert.ok(steps.indexOf(identified("run_standalone")) < steps.indexOf(nativeBuild));
assert.match(nativeBuild, /-StandaloneBuildCapture \$env:UH_NATIVE_BUILD_CAPTURE_MODE/);
assert.match(nativeBuild, /-StandaloneBuildCaptureBackend 'IL2CPP'/);
assert.match(
  nativeBuild,
  /UH_NATIVE_DEBUGGER_STANDARD_HEAP: \$\{\{ inputs.native-debugger-standard-heap \}\}/
);
assert.match(
  nativeBuild,
  /-StandaloneBuildDebuggerStandardHeap:\(\$env:UH_NATIVE_DEBUGGER_STANDARD_HEAP -eq 'true'\)/
);
assert.match(nativeBuild, /-Acceptance 'wproto' -UnityVersion '6000\.6\.0f1'/);
assert.match(
  nativeBuild,
  /ArtifactsPath '\.artifacts\/unity\/6000\.6\.0f1-standalone\/build-only-diagnostics'/
);
assert.match(nativeBuild, /UH_CENTRAL_LICENSE_RETURN: "true"/);
assert.doesNotMatch(nativeBuild, /continue-on-error|CompareLoaderSnaps/);
assert.match(
  workflow,
  /Standalone native diagnostics require acceptance=none; no timing campaign may run/
);
const captureBuildWhen = predicate(nativeBuild);
const pythonBuildWhen = predicate(nativeBuildPython);
let nativeBuildControls = 0;
for (const event of ["workflow_dispatch", "push", "pull_request"]) {
  for (const mode of ["standalone", "editmode", "playmode", "all"]) {
    for (const acceptance of ["none", "wproto", "all"]) {
      for (const version of ["2021.3.45f1", "2022.3.45f1", "6000.5.2f1", "6000.6.0f1"]) {
        for (const requested of [undefined, false, true]) {
          for (const cancelled of [false, true]) {
            for (const acquired of ["false", "true"]) {
              for (const standalone of ["skipped", "failure", "success"]) {
                for (const setup of ["skipped", "failure", "success"]) {
                  const context = {
                    github: { event_name: event },
                    inputs: { "native-diagnostics": requested, "test-mode": mode, acceptance },
                    matrix: { "unity-version": version },
                    cancelled,
                    steps: {
                      unity_lock: { outputs: { acquired } },
                      run_standalone: { outcome: standalone },
                      native_build_python: { outcome: setup },
                      acceptance_node: { outcome: setup }
                    }
                  };
                  const selected =
                    event === "workflow_dispatch" &&
                    requested === true &&
                    mode === "standalone" &&
                    acceptance === "none" &&
                    version === "6000.6.0f1" &&
                    !cancelled &&
                    acquired === "true" &&
                    standalone === "success";
                  assert.equal(Boolean(pythonBuildWhen(context)), selected);
                  assert.equal(Boolean(captureBuildWhen(context)), selected && setup === "success");
                  nativeBuildControls += 2;
                }
              }
            }
          }
        }
      }
    }
  }
}
console.log(
  `${nativeBuildControls} build-only native diagnostic predicate and wiring controls passed.`
);

const matrixConfig = workflow.match(/^  matrix-config:\n([\s\S]*?)(?=^  [\w-]+:\n)/m)?.[1];
assert.ok(matrixConfig);
const combination = matrixConfig.match(/^      combine-variants: >-\n((?:        [^\n]+\n)+)/m);
assert.ok(combination, "matrix-config must publish the shared scheduling decision");
const combineSelectedVariants = expression(combination[1].trim());
for (const event of ["pull_request", "push", "workflow_dispatch"]) {
  for (const lane of ["split", "combined"]) {
    for (const versions of [undefined, "[]", '["2021.3.45f1"]', '["6000.6.0f1"]']) {
      for (const modes of [
        "",
        "[]",
        '["editmode","playmode"]',
        '["editmode","playmode","standalone"]'
      ]) {
        assert.equal(
          Boolean(
            combineSelectedVariants({
              github: { event_name: event },
              inputs: { "latest-mode-scheduling": lane },
              steps: { resolve: { outputs: { "unity-versions": versions, "test-modes": modes } } }
            })
          ),
          versions === '["6000.6.0f1"]' &&
            modes !== "" &&
            modes !== "[]" &&
            (event !== "workflow_dispatch" || lane === "combined")
        );
      }
    }
  }
}
const directSelection = matrixConfig
  .split(/(?=^      - name:)/m)
  .find((step) => step.startsWith("      - name: Validate Standalone Direct control selection\n"));
assert.ok(directSelection, "Hosted Direct selection must precede licensed jobs");
assert.match(
  directSelection,
  /run: uv run --project scripts\/python~ --locked --no-dev python scripts\/unity\/native_build_selection\.py direct/
);
const setupPythonIndex = matrixConfig.indexOf("uses: ./.github/actions/setup-python-tools");
assert.ok(setupPythonIndex >= 0, "Python tooling setup must exist in matrix-config");
assert.ok(
  setupPythonIndex < matrixConfig.indexOf(directSelection),
  "Python tooling setup must precede Direct selection"
);
assert.match(directSelection, /UH_NATIVE_DIAGNOSTICS: \$\{\{ inputs.native-diagnostics \}\}/);
assert.match(directSelection, /UH_NATIVE_MODE: \$\{\{ inputs.test-mode \}\}/);
assert.match(directSelection, /UH_NATIVE_ACCEPTANCE: \$\{\{ inputs.acceptance \}\}/);
for (const event of ["workflow_dispatch", "pull_request", "push", "schedule"]) {
  for (const direct of [false, true]) {
    for (const cancelled of [false, true]) {
      assert.equal(
        predicate(directSelection)({
          cancelled,
          github: { event_name: event },
          inputs: { "native-build-direct-control": direct }
        }),
        !cancelled && event === "workflow_dispatch" && direct
      );
    }
  }
}
const captureModeExpression = nativeBuild.match(
  /^          UH_NATIVE_BUILD_CAPTURE_MODE: (.+)$/m
)?.[1];
assert.ok(captureModeExpression);
for (const direct of [undefined, false, true]) {
  assert.equal(
    expression(captureModeExpression)({ inputs: { "native-build-direct-control": direct } }),
    direct === true ? "Direct" : "Debugger"
  );
}
const heapSelection = matrixConfig.match(
  /- name: Validate Standalone debugger heap selection\n[\s\S]*?(?=\n      - name:)/
)?.[0];
assert.ok(heapSelection);
assert.match(
  heapSelection,
  /run: uv run --project scripts\/python~ --locked --no-dev python scripts\/unity\/native_build_selection\.py heap/
);
for (const [field, input] of [
  ["UH_NATIVE_DIAGNOSTICS", "native-diagnostics"],
  ["UH_NATIVE_MODE", "test-mode"],
  ["UH_NATIVE_ACCEPTANCE", "acceptance"],
  ["UH_NATIVE_DIRECT_CONTROL", "native-build-direct-control"]
]) {
  assert.ok(heapSelection.includes(field + ": ${{ inputs." + input + " }}"));
}
for (const event of ["workflow_dispatch", "pull_request", "push", "schedule"]) {
  for (const heap of [false, true]) {
    for (const cancelled of [false, true]) {
      assert.equal(
        predicate(heapSelection)({
          cancelled,
          github: { event_name: event },
          inputs: { "native-debugger-standard-heap": heap }
        }),
        !cancelled && event === "workflow_dispatch" && heap
      );
    }
  }
}
const attachOption = workflow.match(
  /^      native-build-attach-control:\n((?:        [^\n]*\n|\n)+)/m
)[1];
assert.match(attachOption, /^        default: false$/m);
assert.match(attachOption, /^        type: boolean$/m);
const attachSelection = matrixConfig.match(
  /- name: Validate Standalone debugger attachment selection\n[\s\S]*?(?=\n      - name:)/
)[0];
const attachFields = [
  ["UH_NATIVE_DIAGNOSTICS", "native-diagnostics", "true"],
  ["UH_NATIVE_MODE", "test-mode", "standalone"],
  ["UH_NATIVE_ACCEPTANCE", "acceptance", "none"],
  ["UH_NATIVE_DIRECT_CONTROL", "native-build-direct-control", "false"],
  ["UH_NATIVE_STANDARD_HEAP", "native-debugger-standard-heap", "false"]
];
for (const [field, input] of attachFields) {
  assert.ok(attachSelection.includes(`${field}: \u0024{{ inputs.${input} }}`));
}
assert.match(
  attachSelection,
  /run: uv run --project scripts\/python~ --locked --no-dev python scripts\/unity\/native_build_selection\.py attach/
);
assert.match(
  nativeBuild,
  /UH_NATIVE_ATTACH_CONTROL: \$\{\{ inputs.native-build-attach-control \}\}/
);
assert.match(
  nativeBuild,
  /-StandaloneBuildAttachToDirect:\(\$env:UH_NATIVE_ATTACH_CONTROL -eq 'true'\)/
);
for (const event of ["workflow_dispatch", "pull_request", "push", "schedule"]) {
  for (const attach of [false, true]) {
    for (const cancelled of [false, true]) {
      for (const startup of [false, true]) {
        assert.equal(
          predicate(attachSelection)({
            cancelled,
            github: { event_name: event },
            inputs: {
              "native-build-attach-control": attach,
              "native-build-attach-after-startup": startup,
              "native-build-attach-after-shutdown": false
            }
          }),
          !cancelled && event === "workflow_dispatch" && (attach || startup)
        );
      }
    }
  }
}
const startupOption = workflow.match(
  /^      native-build-attach-after-startup:\n((?:        [^\n]*\n|\n)+)/m
)[1];
assert.match(startupOption, /^        default: false$/m);
assert.match(startupOption, /^        type: boolean$/m);
for (const [field, input] of [
  ["UH_NATIVE_ATTACH_CONTROL", "native-build-attach-control"],
  ["UH_NATIVE_ATTACH_AFTER_STARTUP", "native-build-attach-after-startup"]
]) {
  assert.ok(attachSelection.includes(`${field}: \u0024{{ inputs.${input} }}`));
}
assert.match(
  nativeBuild,
  /UH_NATIVE_ATTACH_AFTER_STARTUP: \$\{\{ inputs.native-build-attach-after-startup \}\}/
);
assert.match(
  nativeBuild,
  /-StandaloneBuildAttachAfterStartup:\(\$env:UH_NATIVE_ATTACH_AFTER_STARTUP -eq 'true'\)/
);
const shutdownOption = workflow.match(
  /^      native-build-attach-after-shutdown:\n((?:        [^\n]*\n|\n)+)/m
)[1];
assert.match(shutdownOption, /^        default: false$/m);
assert.match(shutdownOption, /^        type: boolean$/m);
assert.ok(
  attachSelection.includes(
    "UH_NATIVE_ATTACH_AFTER_SHUTDOWN: ${{ inputs.native-build-attach-after-shutdown }}"
  )
);
assert.ok(
  nativeBuild.includes(
    "UH_NATIVE_ATTACH_AFTER_SHUTDOWN: ${{ inputs.native-build-attach-after-shutdown }}"
  )
);
assert.ok(
  nativeBuild.includes(
    "-StandaloneBuildAttachAfterShutdown:($env:UH_NATIVE_ATTACH_AFTER_SHUTDOWN -eq 'true')"
  )
);
for (const event of ["workflow_dispatch", "push", "pull_request"]) {
  for (const cancelled of [true, false]) {
    for (const attach of [true, false]) {
      for (const startup of [true, false]) {
        for (const shutdown of [true, false]) {
          assert.equal(
            predicate(attachSelection)({
              cancelled,
              github: { event_name: event },
              inputs: {
                "native-build-attach-control": attach,
                "native-build-attach-after-startup": startup,
                "native-build-attach-after-shutdown": shutdown
              }
            }),
            !cancelled && event === "workflow_dispatch" && (attach || startup || shutdown)
          );
        }
      }
    }
  }
}
let historicalAggregateControls = 0;
for (const name of [
  "unity-tests-aggregate",
  "unity-tests-single-threaded-aggregate",
  "unitypackage-smoke-aggregate"
]) {
  const block = workflow.match(
    new RegExp("^  " + name + ":\n([\\s\\S]*?)(?=^  [\\w-]+:\n)", "m")
  )?.[1];
  assert.ok(block, `${name} must exist`);
  assert.ok(!block.includes("HISTORICAL_READBACK"));
  const condition = expression(block.match(/^    if: (.+)$/m)?.[1]);
  for (const event of ["push", "pull_request", "workflow_dispatch"]) {
    for (const request of ["", "123"]) {
      for (const outcome of ["success", "failure", "cancelled", "skipped"]) {
        assert.equal(
          Boolean(
            condition({
              always: () => true,
              github: { event_name: event },
              inputs: { "native-readback-run-id": request },
              needs: {
                "unity-tests": { result: outcome },
                "matrix-config": { outputs: { "combine-variants": "false" } }
              }
            })
          ),
          name === "unity-tests-single-threaded-aggregate" ||
            event !== "workflow_dispatch" ||
            request === ""
        );
        historicalAggregateControls++;
      }
    }
  }
  const program = block.match(/^        run: \|\n([\s\S]+)$/m)?.[1]?.replace(/^ {10}/gm, "");
  assert.ok(program, `${name} needs an executable result gate`);
  const outcomes = ["success", "failure", "cancelled", "skipped"];
  const splitAggregate = name === "unity-tests-single-threaded-aggregate";
  const laneCases = splitAggregate
    ? [
        ["workflow_dispatch", "", "false", true],
        ["workflow_dispatch", "", "true", false],
        ["workflow_dispatch", "123", "false", false],
        ["push", "", "false", false],
        ["pull_request", "", "false", false]
      ]
    : [["", "", "", true]];
  const laneSource = block.match(/^          LANE_SELECTED: >-\n((?: {12}[^\n]+\n)+)/m)?.[1];
  if (splitAggregate) assert.ok(laneSource, "Split aggregate must select its lane");
  const evaluateLane = laneSource ? expression(laneSource) : undefined;
  for (const [event, request, combined, expectedSelection] of laneCases) {
    const laneSelected =
      evaluateLane?.({
        github: { event_name: event },
        inputs: { "native-readback-run-id": request },
        needs: { "matrix-config": { outputs: { "combine-variants": combined } } }
      }) ?? true;
    assert.equal(laneSelected, expectedSelection, `${name} lane selection for ${event}`);
    for (const [fork, dependabot] of [
      [false, false],
      [true, false],
      [false, true]
    ]) {
      for (const preflight of outcomes) {
        for (const licensed of outcomes) {
          const accepted =
            fork || dependabot
              ? preflight === "skipped" && licensed === "skipped"
              : preflight === "success" && licensed === (expectedSelection ? "success" : "skipped");
          const result = spawnSync("bash", ["-c", program], {
            encoding: "utf8",
            env: {
              ...process.env,
              FORK_PR: String(fork),
              DEPENDABOT_PR: String(dependabot),
              RUNNER_PREFLIGHT_RESULT: preflight,
              UNITY_TESTS_RESULT: licensed,
              LANE_SELECTED: String(laneSelected)
            }
          });
          assert.ifError(result.error);
          assert.equal(
            result.status === 0,
            accepted,
            `${name}: ${JSON.stringify({ event, request, combined, fork, dependabot, preflight, licensed })}: ${result.stderr}`
          );
          historicalAggregateControls++;
        }
      }
    }
  }
}
console.log(
  `${historicalAggregateControls} diagnostic exclusion and executed qualification result controls passed.`
);
let unitySkipControls = 0;
for (const name of ["unity-tests", "unitypackage-smoke"]) {
  const block = workflow.match(
    new RegExp(`^  ${name}:\\n([\\s\\S]*?)(?=^  [\\w-]+:\\n)`, "m")
  )?.[1];
  assert.ok(block, name);
  const gate = jobGate(block);
  for (const event of ["pull_request", "push", "workflow_dispatch"]) {
    for (const skip of ["true", "false", "", undefined]) {
      const context = {
        github: {
          event_name: event,
          repository: "Org/Repo",
          ref_protected: true,
          event: {
            pull_request: {
              head: { repo: { full_name: "Org/Repo" } },
              user: { login: "developer" }
            }
          }
        },
        inputs: { "native-readback-run-id": "" },
        cancelled: false,
        steps: {},
        needs: {
          "matrix-config": {
            result: "success",
            outputs: {
              "test-modes": '["editmode","playmode"]',
              superseded: "false",
              "unity-skip": skip
            }
          },
          "runner-preflight": { result: "success" }
        }
      };
      assert.equal(
        Boolean(gate(context)),
        !(event === "pull_request" && skip === "true"),
        `${name} queues unless a pull request's resolver proved no Unity input: ${event}/${skip}`
      );
      unitySkipControls++;
    }
  }
}
console.log(`${unitySkipControls} resolver skip job-gate controls passed.`);
