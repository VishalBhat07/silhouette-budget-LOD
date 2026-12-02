# Allocation manuscript

**Silhouette-Guided Level of Detail for Real-Time Rendering: Allocating Mesh Detail Under a Shared Triangle Budget**

Open [main.pdf](main.pdf) to read the manuscript. Edit [main.tex](main.tex) and the files in [sections](sections/) to revise it. The [results source map](RESULTS_SOURCES.md) links the claims, tables, and figures to the archived evidence. The folder includes the bibliography, IEEE Access layout files, generated tables, figure PDFs, frozen observations, and verification scripts.

The attached GPU scheduling paper was used to identify the double-column IEEE Access layout and the level of detail expected in the methods and results. The text, experiments, graphs, and scene images here describe Orbital Salvage.

## Build the PDF

Use pdfLaTeX and BibTeX with a standard LaTeX distribution. From this folder:

```sh
make pdf
```

On Overleaf, upload the manuscript folder, set the main document to `main.tex`, and choose **pdfLaTeX**. The included class, style, maps, fonts, and logos are from the [official IEEE Access LaTeX template](https://ieeeaccess.ieee.org/authors/preparing-your-article/). Keep them beside `main.tex`. The Python data and scripts are needed for regeneration and verification. The PDF build uses the already generated table and figure files.

## Verify and regenerate the evidence

```sh
make check
python3 -m pip install -r requirements.txt
make tables figures
make pdf
```

`make check` uses only the Python standard library. It should report that 12,960 timing decisions agree with the workbench quality capture, then compare four regenerated CSVs with the archived summaries. The figure regeneration uses Matplotlib, NumPy, and Pillow. The development captures are kept separately from the held-out scenes.

| Path | Contents |
| --- | --- |
| `sections/` | Introduction through appendices, in editable LaTeX |
| `tables/` | Generated LaTeX tables from archived raw and summary data |
| `figures/` | Manuscript figures and archived companion plots |
| `data/allocation-quality/` | Held-out pose and mask observations, transitions, and calibration by scene |
| `data/allocation-timing/` | Raw timing samples, hardware metadata, and model payload sizes |
| `data/allocation-benchmarks/` | Recorded numeric summaries and matching source fingerprints |
| `data/reliability-development/` and `data/guided-development/` | Prior development observations and illustrative demo crops |
| `context/` | Frozen protocol, implementation plan, benchmark reports, and reproduction notes |
| `scripts/` | Analysis and data-to-LaTeX or PDF figure generation |
