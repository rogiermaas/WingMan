//go:build !linux

package main

import "errors"

func processCPU() (float64, error) { return 0, errors.New("resource counters require Linux") }
