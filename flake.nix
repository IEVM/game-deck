{
  description = "GameDeck: development environment";

  inputs.nixpkgs.url = "github:NixOS/nixpkgs/nixos-unstable";

  outputs =
    { nixpkgs, ... }:
    let
      systems = [
        "x86_64-linux"
        "aarch64-linux"
      ];
      forAllSystems = f: nixpkgs.lib.genAttrs systems (system: f nixpkgs.legacyPackages.${system});
    in
    {
      # The same shell is used locally and in CI, so both build with identical tools.
      devShells = forAllSystems (
        pkgs:
        let
          dotnet = {
            # Test projects run as native executables; on NixOS they only find the
            # runtime through DOTNET_ROOT, as there is no /usr/share/dotnet.
            DOTNET_ROOT = "${pkgs.dotnet-sdk_11}/share/dotnet";
            DOTNET_CLI_TELEMETRY_OPTOUT = "1";
            DOTNET_NOLOGO = "1";
            DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1";
          };
        in
        rec {
          default = pkgs.mkShell (
            dotnet
            // {
              packages = [
                pkgs.dotnet-sdk_11
                pkgs.actionlint
                pkgs.check-jsonschema
                pkgs.gitleaks
                pkgs.shellcheck
                pkgs.trivy
                pkgs.nixfmt
                # The backup tests run the real restic, as the panel's image does.
                pkgs.restic
              ];
            }
          );

          # For the browser tests (.github/scripts/test-browser.sh), kept apart as Chromium
          # is large. Playwright's own Node.js and browsers do not run on NixOS, so it gets
          # these: Node.js here, Chromium through the script.
          browser = pkgs.mkShell (
            dotnet
            // {
              inputsFrom = [ default ];
              packages = [ pkgs.chromium ];
              PLAYWRIGHT_NODEJS_PATH = "${pkgs.nodejs}/bin/node";
            }
          );
        }
      );

      formatter = forAllSystems (pkgs: pkgs.nixfmt);
    };
}
