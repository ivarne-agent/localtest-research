package osutil_test

import (
	"context"
	"errors"
	"path/filepath"
	"testing"

	"altinn.studio/studioctl/internal/osutil"
)

func TestAcquireFileLock_BlocksSecondLock(t *testing.T) {
	t.Parallel()

	path := filepath.Join(t.TempDir(), "test.lock")
	lock, err := osutil.AcquireFileLock(context.Background(), path)
	if err != nil {
		t.Fatalf("AcquireFileLock() error = %v", err)
	}
	defer func() {
		if closeErr := lock.Close(); closeErr != nil {
			t.Fatalf("Close() error = %v", closeErr)
		}
	}()

	ctx, cancel := context.WithCancel(context.Background())
	cancel()

	_, err = osutil.AcquireFileLock(ctx, path)
	if !errors.Is(err, context.Canceled) {
		t.Fatalf("AcquireFileLock() error = %v, want context canceled", err)
	}
}

func TestTryAcquireFileLock_RefusesAHeldLockAtOnce(t *testing.T) {
	t.Parallel()

	path := filepath.Join(t.TempDir(), "test.lock")
	ctx := context.Background()
	lock, err := osutil.TryAcquireFileLock(ctx, path)
	if err != nil {
		t.Fatalf("TryAcquireFileLock() error = %v", err)
	}
	if _, secondErr := osutil.TryAcquireFileLock(ctx, path); !errors.Is(secondErr, osutil.ErrFileLocked) {
		t.Fatalf("second TryAcquireFileLock() error = %v, want ErrFileLocked", secondErr)
	}
	if closeErr := lock.Close(); closeErr != nil {
		t.Fatalf("Close() error = %v", closeErr)
	}
	again, err := osutil.TryAcquireFileLock(ctx, path)
	if err != nil {
		t.Fatalf("TryAcquireFileLock() after Close error = %v", err)
	}
	if closeErr := again.Close(); closeErr != nil {
		t.Fatalf("Close() error = %v", closeErr)
	}
}
