PDFLATEX ?= pdflatex
BIBTEX ?= bibtex
PYTHON ?= python3

.PHONY: all pdf tables figures check clean

all: pdf

pdf:
	$(PDFLATEX) -interaction=nonstopmode -halt-on-error main.tex
	$(BIBTEX) main
	$(PDFLATEX) -interaction=nonstopmode -halt-on-error main.tex
	$(PDFLATEX) -interaction=nonstopmode -halt-on-error main.tex

tables:
	$(PYTHON) scripts/generate_tables.py

figures:
	$(PYTHON) scripts/generate_figures.py

check:
	$(PYTHON) scripts/analyze_locked_allocation.py \
		--quality data/allocation-quality \
		--timing data/allocation-timing \
		--out build/verified
	for table in quality-summary quality-matched quality-by-family timing-summary; do \
		cmp "data/allocation-benchmarks/$$table.csv" "build/verified/$$table.csv" || exit 1; \
	done

clean:
	$(RM) main.aux main.bbl main.blg main.log main.out main.synctex.gz
