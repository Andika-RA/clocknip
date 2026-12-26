# Contributing to Clocknip

Thank you for helping improve Clocknip. Contributions, bug reports, and real-hardware test results are welcome.

## Pull Request Workflow

1. Fork the repository (or create a branch if you are a collaborator).
2. Keep changes focused on a single fix, feature, or verification report.
3. Verify your build succeeds locally with `build.cmd`.
4. Open a Pull Request targeting `main` and describe what changed and how you tested it.

Direct pushes to `main` are blocked by branch protection. Every change goes through a Pull Request and review.

## Code Guidelines

- `build.cmd` compiles using .NET Framework 4.x `csc.exe` targeting **C# 5**. Avoid C# 6+ syntax such as interpolated strings (`$""`), null-conditional operators (`?.`), `out var`, and expression-bodied members.
- Do not commit binaries built into `app/` or temporary files under `stage/`.
- Keep changes lightweight and avoid heavy external dependencies.

## Testing & Diagnostics

To run a non-elevated self-test (useful for checking build health, GPU label, CPU clock, and PawnIO detection):

```bat
cd app
Clocknip.exe --noelevate --allowmulti --selftest %TEMP%\clocknip-selftest.txt
type %TEMP%\clocknip-selftest.txt
```

Remember to exit any running elevated `Clocknip.exe` before rebuilding into `app\`, or build into a separate folder:

```bat
set OUTDIR=app_test
build.cmd
```

## Hardware Verification

We actively collect test results for untested hardware (see open `help wanted` issues):

- Discrete NVIDIA GeForce GTX / RTX GPUs (#5)
- Discrete AMD Radeon RX GPUs (#6)
- Dual-GPU / hybrid laptops with iGPU + dGPU sleep/wake (#7)

When submitting verification results, include screenshots comparing Clocknip against Task Manager, HWiNFO, Adrenalin, or `nvidia-smi`.

## License

By contributing, you agree that your contributions will be licensed under the [MIT License](LICENSE).
