# app-pipeline.yml
Azure DevOps pipeline that checks and tests the Notification API and deploys it to an Azure Linux Web App. A push to `main` tests and deploys; a pull request into `main` only runs the checks and tests. The `agentPool` parameter picks the self-hosted `Default` pool or the Microsoft-hosted `Azure Pipelines` pool. It defaults to `Default`, so pushes and pull requests use the self-hosted pool, and a manual run only needs a change to use the hosted pool.

### Steps
| # | Step | What it does |
|---|------|--------------|
| 1 | Checkout | Checks out with `clean: true`, so leftover `bin/`, `obj/` and `TestResults/` from the last run on the self-hosted agent are removed |
| 2 | Install .NET 10 SDK / Install Mailpit | Hosted pool only. The `Default` agent already has both |
| 3 | NuGet authenticate | Authenticates to the `zuhid_artifacts` feed so `Zuhid.Base` can be restored |
| 4 | Cache NuGet packages | Caches `$(Pipeline.Workspace)/.nuget/packages`, keyed on every `.csproj` |
| 5 | Restore / Restore local tools | Restores `Notification.slnx` in Release, and `reportgenerator` from `dotnet-tools.json` |
| 6 | Download / Copy keys | Downloads the RSA keys from Secure files and copies them into `Notification/Keys` |
| 7 | Verify static code analysis | Builds the solution in Release with `-warnaserror`. This is the only build. Later steps use `--no-build` |
| 8 | Check vulnerable packages | Fails if any direct or transitive package has a known vulnerability |
| 9 | Start Mailpit | Starts Mailpit (SMTP on `localhost:1025`, API on `localhost:8025`), unless it is already running |
| 10 | Run tests | Runs `Notification.Tests` with code coverage and `--blame-hang`, and publishes the test results |
| 11 | Verify code coverage | Fails if line coverage is below 70% |
| 12 | Publish code coverage | Publishes the Cobertura coverage report, even when tests fail |
| 13 | Publish code / Publish artifact | Not on pull requests. Publishes `Notification.csproj` as a zip and stores it as a build artifact |
| 14 | Deploy Azure Web App | Not on pull requests. Deploys the zip to the `zu-app-test-notification` App Service |
| 15 | Mailpit logs | Only when the job fails. Prints the Mailpit log |

### Why Release configuration
In Debug, `Notification.csproj` references the local `../../Base.CSharp` project, which is not on the build agent. In Release it uses the `Zuhid.Base` NuGet package instead, so the pipeline restores, tests and publishes in Release.

### Design notes
These are the reasons behind the choices in `app-pipeline.yml`. The YAML itself only carries short comments.

- **Triggers:** a push to `main` tests and deploys. A pull request into `main` only tests. `isDeployable` is false when `Build.Reason` is `PullRequest`, and the publish and deploy steps are conditioned on it.
- **Pool inside the job:** template expressions such as `${{ parameters.agentPool }}` only expand in stages, jobs, steps and containers, so the pool is set on the job rather than at the root of the pipeline.
- **Timeout:** the job is capped at 20 minutes. Without a cap, a test hung on an unreachable Mailpit would use the 60-minute default.
- **Clean checkout:** `clean: true` runs `git clean -ffdx`, which removes `bin/`, `obj/` and `Notification.Tests/TestResults/` from the previous run. This only matters on the self-hosted `Default` pool, where the workspace persists. It matters there because the test step runs with `--no-build`.
- **`NUGET_PACKAGES`:** the package folder is moved out of the user profile so the cache step uses the same path on both pools. Otherwise it would be `~/.nuget/packages` on one pool and whatever the self-hosted agent's user has on the other.
- **Cache key:** the cache is keyed on every `.csproj`, because those pin the package versions. There is no `packages.lock.json` in this repo. On a miss, the cache falls back to the last cache for this OS, and restore then fetches only what changed.
- **One restore:** the solution is restored once, with the build configuration, because the configuration decides whether `Zuhid.Base` is a package or a project reference. Every later step runs with `--no-restore`.
- **Keys before the build:** `Notification.csproj` copies `Keys/**` into the build output, so the keys must be in `Notification/Keys` before the build step runs.
- **One build:** `Verify static code analysis` is the only explicit build. `-warnaserror` fails the run on any compiler or analyzer warning, and the step needs no Mailpit, so a bad change fails here before the slower tests. The test and publish steps reuse its output with `--no-build`, so their configuration must match it or the test host finds nothing.
- **Vulnerable packages:** a known CVE in a direct or transitive dependency fails the run. `dotnet list package --vulnerable` exits 0 whatever it finds, so the step reads its output instead of its exit code. It runs with `--no-restore` and `Configuration=Release` in its environment. Without `--no-restore`, it would restore the solution again in Debug, which has no `Zuhid.Base` package. That would overwrite `project.assets.json` after the build, and `Publish code` (`--no-build`) would then leave every package DLL out of the zip. The app would then fail on startup with `Could not load file or assembly 'Zuhid.Base'`. `dotnet list package` has no `-p` option, so the configuration is passed as an environment variable, which MSBuild reads as a property. There is deliberately no `--outdated` check: a new upstream release has nothing to do with the change under review. To upgrade packages, run `update_dotnet_packages` in `scripts.sh`.
- **Mailpit reuse:** if something is already listening on port 8025 (the self-hosted agent may keep a Mailpit running), the pipeline uses it. Otherwise it starts one and waits up to 30 seconds for it.
- **`--blame-hang`:** when Mailpit is unreachable, the usual symptom is a test that never returns. `--blame-hang-timeout 5m` names that test and collects a dump, instead of the job hitting its timeout with nothing to show for it.
- **Coverage directory:** `DotNetCoreCLI@2` with `publishTestResults: true` appends its own `--results-directory $(Agent.TempDirectory)`, so the coverage XML lands there. Passing `--results-directory` ourselves does not work, because the task's copy comes later and wins. `coverageDirectory` names that path so the gate and the publish step agree on it.
- **Coverage gate:** coverlet's `Threshold` option belongs to `coverlet.msbuild` and `coverlet.console`. The `XPlat Code Coverage` collector ignores it silently, so a threshold in `coverlet.runsettings` would enforce nothing. `reportgenerator` exits non-zero below `minimumCoverageThresholds`, which is what fails the step.
  - `minimumCoverageThresholds` is a reportgenerator setting, not a dashed parameter, so it is passed without a leading dash. With a dash, reportgenerator logs "Unknown command line parameter", still exits 0, and the gate does nothing.
  - The summary is printed after reportgenerator runs, and its exit code is returned afterwards. Ending the script with a bare `cat` would hide the failure.
  - The gate runs on `succeeded()`, not `succeededOrFailed()`. A failed test run produces partial coverage, and a "below 70%" error on top of the real failure would be misleading. Publishing the coverage report still runs either way.

### Variables
| Name | Value | Purpose |
|------|-------|---------|
| `solution` | `Notification.slnx` | Solution to restore, build and scan |
| `appProject` | `Notification/Notification.csproj` | Project to publish and deploy |
| `testProject` | `Notification.Tests/Notification.Tests.csproj` | Project to test |
| `buildConfiguration` | `Release` | Build configuration for restore, build, test and publish |
| `NUGET_PACKAGES` | `$(Pipeline.Workspace)/.nuget/packages` | NuGet package folder, the same path on both pools, used by the cache step |
| `coverageDirectory` | `$(Agent.TempDirectory)` | Where the test task writes the coverage XML |
| `mailpitLog` | `$(Agent.TempDirectory)/mailpit.log` | Mailpit output when the pipeline starts it |
| `isDeployable` | `true` unless `Build.Reason` is `PullRequest` | Turns the publish and deploy steps on or off |

### Setup in Azure DevOps
1. **Secure files:** the `Keys` folder is gitignored. Under **Pipelines → Library → Secure files**, upload the keys with these names and authorize the pipeline to use them:
   - `notification-private.key`
   - `notification-public.key`

   To generate a new key pair, run `generate_rsa_keys` in `scripts.sh`.
2. **Mailpit:** the integration tests use a Mailpit on the agent itself. The `Default` pool agent needs the `mailpit` binary on its `PATH` (the agent image installs it to `/usr/local/bin`). The pipeline starts it on `localhost:1025` (SMTP) and `localhost:8025` (API) if it is not already running. Docker is not needed. Set the `MAILPIT_URL` environment variable to point the tests at another Mailpit API.
3. **Feed access:** the pipeline's build service identity needs **Reader** access to the `zuhid_artifacts` feed.
4. **Service connection:** an Azure Resource Manager service connection named `service-connection-zuhid` must exist and have access to the Web App.
5. **Web App:** a Linux App Service named `zu-app-test-notification` must exist. To use another name, change `appName` in the deploy step.
6. **Create the pipeline:** go to **Pipelines → New pipeline**, pick this repository, choose **Existing Azure Pipelines YAML file**, and select `/DevOps/app-pipeline.yml`.

### Running the tests locally
`scripts.sh` runs the tests with coverage and opens an HTML coverage report. It builds in Debug, against the local `Base.CSharp` project:
```sh
./scripts.sh # runs run_test "Notification.Tests"
```

To run the tests the way the pipeline does, in Release against the `Zuhid.Base` package:
```sh
dotnet test Notification.Tests/Notification.Tests.csproj --configuration Release --settings Notification.Tests/coverlet.runsettings --collect "XPlat Code Coverage"
```
