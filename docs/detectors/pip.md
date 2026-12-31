# Pip Detection

## Requirements

Pip detection depends on the following to successfully run:

- Python 2 or Python 3
- Internet connection
- One or more `setup.py` or `requirements.txt` files

## Detection strategy

### Installation Report (PipReportDetector)
The `--report` option of the `pip install` command produces a detailed JSON report of what it did install (or what it would have installed). 
See https://pip.pypa.io/en/stable/reference/installation-report/#specification for more details.

Serialization specifications:
- https://packaging.python.org/en/latest/specifications/core-metadata/
- https://peps.python.org/pep-0508/
- https://peps.python.org/pep-0301/

The detector can also pick up installation reports that have already been generated in the same directory as the `setup.py` or `requirements.txt` files, 
as long as the report adheres to the following naming scheme: `component-detection-pip-report.json` or `*.component-detection-pip-report.json`

PipReport can run code from the scanned repository:
- Generating a report runs `pip install --dry-run --report`. A dry run skips installation but not metadata generation, so pip can still run the project's `setup.py` and the build code of source-only dependencies.
- `SourceCodeScan`, the fallback after a failed report, and validation of pre-generated reports for `setup.py` all execute `setup.py` through `distutils.core.run_setup`. These paths don't invoke pip or resolve dependencies, but `setup.py` itself can run arbitrary code, including network access.
- On those paths, `requirements.txt` files are only read as text.

Run detection where you would run the project's own install, or set `PipReportOverrideBehavior=Skip` to disable PipReport entirely.

### Legacy Detection (PipDetector, SimplePipDetector)

Pip detection is performed by running the following code snippet on every *setup.py*:

```python
    import distutils.core;
    setup = distutils.core.run_setup({setup.py});
    print(setup.install_requires);
```

The code above allows Pip detection to detect any runtime dependencies.

`requirements.txt` files are parsed; a Git component is created for every `git+` url.

For every top level component, Pip detection makes http calls to Pip in order to determine latest version available, as well as to resolve the dependency tree by parsing the `METADATA` file on a given release's `bdist_wheel` or `bdist_egg`.

Full dependency graph generation is supported.

## Known limitations

Dev dependency tagging is not supported.

Pip detection will not run if `python` is unavailable.

If no `bdist_wheel` or `bdist_egg` are available for a given component, dependencies will not be fetched.

If no internet connection or a component cannot be found in PyPi, said component and its dependencies will be skipped.

## Environment Variables

The environment variable `PyPiMaxCacheEntries` is used to control the size of the in-memory LRU cache that caches responses from PyPi.
The default value is 4096.

The enviroment variable `PIP_INDEX_URL` is used to determine what package feed should be used for `pip install --report` detection.
The default value will use the PyPi index unless pip defaults have been configured globally.

The environment variable `PipReportOverrideBehavior` is used to override pip report with one of the following detection strategies.
- `Skip`: Will not run pip detection
- `SourceCodeScan`: Scan `setup.py` and `requirements.txt` files, and record components explicitly from the package files without hitting a remote feed. Does not compile a dependency graph.

The environment variable `PipReportSkipFallbackOnFailure` is used to skip the default fallback behavior if pip report fails. Default behavior scans `setup.py` and `requirements.txt` files, and record components explicitly from the package files without hitting a remote feed. Does not compile a dependency graph.

The environment variable `PipReportFileLevelTimeoutSeconds` is used to control the timeout limit for generating the PipReport for individual files. This defaults to the overall timeout.

The environment variable `PipReportDisableFastDeps` is used to disable the fast deps feature in PipReport.

The enviroment variable `PipReportIgnoreFileLevelIndexUrl` is used to ignore index options that can be provided in the requirements.txt file (`--index-url`/`-i`/`--pypi-url`, `--extra-index-url`, and `--no-index`), so that pip uses the index configured for the build (`PIP_INDEX_URL` or pip defaults) instead of indexes set in the file. Options in nested files referenced with `-r` or `-c` are not removed. Other options, such as `--find-links`, are kept. This setting keeps the report consistent with the build's package index; it is not a security control. Which package sources pip can reach is determined by the build environment, for example network policy and pip configuration. See the [requirements file format](https://pip.pypa.io/en/stable/reference/requirements-file-format/#global-options) for the supported options.

The enviroment variable `PipReportPersistReports` allows the PipReport detector to persist the reports that it generates, rather than cleaning them up after constructing the dependency graph.
