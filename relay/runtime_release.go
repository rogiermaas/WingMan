package main

import (
	"bytes"
	"crypto/sha256"
	"debug/pe"
	"encoding/hex"
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"os"
	"path/filepath"
	"regexp"
)

type runtimeRelease struct {
	Version      string `json:"version"`
	Simulator    string `json:"simulator"`
	Architecture string `json:"architecture"`
	Sha256       string `json:"sha256"`
	Size         int    `json:"size"`
}

func publishRuntime(args []string) error {
	flags := flag.NewFlagSet("publish-runtime", flag.ContinueOnError)
	version := flags.String("version", "", "SDK Core version")
	dll := flags.String("source", "", "Unmodified x64 SimConnect.dll")
	license := flags.String("license", "", "SDK redistribution notice or license")
	out := flags.String("out", "", "New, empty staging directory")
	keyPath := flags.String("key", "", "Offline publisher key")
	tested := flags.Bool("verified-2020-and-2024", false, "Exact DLL verified in both simulators")
	if err := flags.Parse(args); err != nil {
		return err
	}
	if !*tested {
		return errors.New("confirm test results for this exact DLL in MSFS 2020 and 2024")
	}
	candidate, versionError := parseVersion(*version)
	if !regexp.MustCompile(`^\d{1,5}\.\d{1,5}\.\d{1,5}$`).MatchString(*version) ||
		versionError != nil || fmt.Sprintf("%d.%d.%d", candidate[0], candidate[1], candidate[2]) != *version ||
		compareVersions(candidate, [4]int{1, 7, 3}) <= 0 {
		return errors.New("runtime version must be newer than 1.7.3")
	}
	info, err := os.Stat(*dll)
	if err != nil {
		return err
	}
	if !info.Mode().IsRegular() || info.Size() <= 0 || info.Size() > 4*1024*1024 {
		return errors.New("invalid runtime size")
	}
	dllData, err := os.ReadFile(*dll)
	if err != nil {
		return err
	}
	image, err := pe.NewFile(bytes.NewReader(dllData))
	if err != nil {
		return err
	}
	defer image.Close()
	if image.FileHeader.Machine != pe.IMAGE_FILE_MACHINE_AMD64 || image.FileHeader.Characteristics&pe.IMAGE_FILE_DLL == 0 {
		return errors.New("expected a Windows x64 DLL")
	}
	if filepath.Base(*license) != "MSFS SDK EULA.pdf" {
		return errors.New("expected the SDK license named MSFS SDK EULA.pdf")
	}
	notice, err := os.ReadFile(*license)
	if err != nil {
		return err
	}
	if len(notice) == 0 {
		return errors.New("empty SDK license")
	}
	key, err := publisherKey(*keyPath)
	if err != nil {
		return err
	}
	digest := sha256.Sum256(dllData)
	payload, err := json.Marshal(runtimeRelease{*version, "msfs2024", "win-x64", hex.EncodeToString(digest[:]), len(dllData)})
	if err != nil {
		return err
	}
	signed, err := signReleasePayload(payload, key)
	if err != nil {
		return err
	}
	if err := os.Mkdir(*out, 0755); err != nil {
		return err
	}
	folder := filepath.Join(*out, "msfs2024-"+*version)
	if err := os.Mkdir(folder, 0755); err != nil {
		return err
	}
	if err := writeNew(filepath.Join(folder, "SimConnect.dll"), dllData, 0644); err != nil {
		return err
	}
	if err := writeNew(filepath.Join(folder, filepath.Base(*license)), notice, 0644); err != nil {
		return err
	}
	if err := writeNew(filepath.Join(*out, "wingman-runtime.json"), signed, 0644); err != nil {
		return err
	}
	fmt.Println("Signed SimConnect runtime staged:", *out)
	return nil
}
