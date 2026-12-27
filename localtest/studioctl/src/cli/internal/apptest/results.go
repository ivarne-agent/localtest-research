package apptest

import (
	"bytes"
	"encoding/json"
	"errors"
	"fmt"
	"os"
	"path/filepath"

	"altinn.studio/studioctl/internal/osutil"
)

// resultsMarker marks a results folder studioctl app test made, which the next run empties first. A folder without it
// that holds anything is never emptied.
const resultsMarker = ".studioctl-app-test"

var errResultsNotOurs = errors.New("the results folder holds files studioctl app test did not write")

// PrepareResults makes an empty results folder: a new one, an empty one, or one an earlier run made (emptied).
func PrepareResults(dir string) error {
	entries, err := os.ReadDir(dir)
	switch {
	case errors.Is(err, os.ErrNotExist):
	case err != nil:
		return fmt.Errorf("read the results folder: %w", err)
	case len(entries) > 0:
		if _, err := os.Stat(filepath.Join(dir, resultsMarker)); err != nil {
			return fmt.Errorf("%w: %s (choose an empty or new folder with --results)", errResultsNotOurs, dir)
		}
		for _, e := range entries {
			if err := os.RemoveAll(filepath.Join(dir, e.Name())); err != nil {
				return fmt.Errorf("empty the results folder: %w", err)
			}
		}
	}
	if err := os.MkdirAll(dir, osutil.DirPermDefault); err != nil {
		return fmt.Errorf("create the results folder: %w", err)
	}
	if err := os.WriteFile(filepath.Join(dir, resultsMarker), nil, osutil.FilePermDefault); err != nil {
		return fmt.Errorf("mark the results folder: %w", err)
	}
	return nil
}

// Result is a test's outcome in the runner's report.
type Result struct {
	File string `json:"file"`
	Name string `json:"name"`
	OK   bool   `json:"ok"`
}

// ReadReport reads a group's report (the runner's --report).
func ReadReport(file string) ([]Result, error) {
	//nolint:gosec // G304: the report in the results folder.
	data, err := os.ReadFile(file)
	if err != nil {
		return nil, fmt.Errorf("read the report: %w", err)
	}
	var report struct {
		Results []Result `json:"results"`
	}
	if err := json.Unmarshal(data, &report); err != nil {
		return nil, fmt.Errorf("read the report %s: %w", file, err)
	}
	return report.Results, nil
}

// CopySchema writes the per-app schema the runner generated beside the tests in each folder, where it changed. It
// returns the files written; none when the runner generated none.
func CopySchema(resultsDir string, dirs []string) ([]string, error) {
	data, err := os.ReadFile(SchemaOutFile(resultsDir))
	if errors.Is(err, os.ErrNotExist) {
		return nil, nil
	}
	if err != nil {
		return nil, fmt.Errorf("read the generated schema: %w", err)
	}
	var written []string
	for _, dir := range dirs {
		target := filepath.Join(dir, SchemaFile)
		//nolint:gosec // G304: the schema beside the developer's tests.
		if current, err := os.ReadFile(target); err == nil && bytes.Equal(current, data) {
			continue
		}
		//nolint:gosec // G703: a folder holding the developer's tests, which they named.
		if err := os.WriteFile(target, data, osutil.FilePermDefault); err != nil {
			return written, fmt.Errorf("write %s: %w", target, err)
		}
		written = append(written, target)
	}
	return written, nil
}
