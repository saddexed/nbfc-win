# Bundled NBFC configs

The `*.xml` files are NBFC model configs, copied unchanged from
[UraniumDonut/nbfc-revive](https://github.com/UraniumDonut/nbfc-revive) `Configs/` (GPL-3.0),
commit `3fe787cf39ed889edb4a73cd5e2f5b4fee27d573` (2026-11-16), 256 files.

They are installed to `<install dir>\Configs`, the last place the service looks:
`C:\ProgramData\nbfc-win\Configs` (user) and NBFC's own `Configs` folder take precedence.

To update: replace the `*.xml` files with a newer upstream copy and update the commit above.
`ConfigLoaderTests.Load_AllBundledConfigs` checks that every file loads.
