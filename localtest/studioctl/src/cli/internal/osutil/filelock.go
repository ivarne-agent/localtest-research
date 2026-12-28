package osutil

import (
	"context"
	"errors"
	"fmt"
	"os"
)

// ErrFileLocked is returned by TryAcquireFileLock when another holder has the lock.
var ErrFileLocked = errors.New("locked by another process")

// TryAcquireFileLock takes the exclusive advisory lock on path when no one holds it, and returns ErrFileLocked at once
// when someone does. The lock ends with Close or with the process.
func TryAcquireFileLock(ctx context.Context, path string) (*FileLock, error) {
	if err := ctx.Err(); err != nil {
		return nil, fmt.Errorf("lock file: %w", err)
	}
	// AcquireFileLock tries once before it looks at the context, so a cancelled one makes it a single try.
	once, cancel := context.WithCancel(ctx)
	cancel()
	lock, err := AcquireFileLock(once, path)
	if errors.Is(err, context.Canceled) {
		return nil, ErrFileLocked
	}
	return lock, err
}

func closeLockFile(file *os.File) error {
	if err := file.Close(); err != nil {
		return fmt.Errorf("close lock file: %w", err)
	}
	return nil
}
