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
      devShells = forAllSystems (pkgs: {
        default = pkgs.mkShell {
          packages = [
            pkgs.dotnet-sdk_11
            pkgs.actionlint
            pkgs.gitleaks
            pkgs.shellcheck
            pkgs.trivy
            pkgs.nixfmt
          ];

          # Test projects run as native executables; on NixOS they only find the
          # runtime through DOTNET_ROOT, as there is no /usr/share/dotnet.
          DOTNET_ROOT = "${pkgs.dotnet-sdk_11}/share/dotnet";
          DOTNET_CLI_TELEMETRY_OPTOUT = "1";
          DOTNET_NOLOGO = "1";
          DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1";
        };
      });

      formatter = forAllSystems (pkgs: pkgs.nixfmt);
    };
}
