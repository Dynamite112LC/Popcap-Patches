# Code signing

Windows SmartScreen warns about downloads that are unsigned, or signed by a publisher it has not built up trust in yet. A self-signed certificate does not help. Only a certificate from a trusted certificate authority counts, and SmartScreen still builds trust ("reputation") over the first downloads.

The release workflow (`.github/workflows/release.yml`) builds the program on GitHub's machines from the tagged commit, so anyone can see how a download was made. It is ready to send each build to [SignPath Foundation](https://signpath.org/), which signs open-source projects for free.

## Steps for the maintainer

1. Apply to SignPath Foundation with this repository. They check that the project is open source (this one is MIT-licensed) and built by a public CI pipeline (GitHub Actions).
2. Once accepted, set up the project in SignPath, linked to this repository and `release.yml`. Note the organization ID, the project slug and the signing-policy slug, and create an API token.
3. In this repository on GitHub, open **Settings → Secrets and variables → Actions**, then add:
   - **Secret** `SIGNPATH_API_TOKEN`: the API token.
   - **Variables** `SIGNPATH_ORGANIZATION_ID`, `SIGNPATH_PROJECT_SLUG` and `SIGNPATH_SIGNING_POLICY_SLUG`.
4. Release as usual: set `<Version>` in `PopcapPatches/PopcapPatches.csproj`, merge to `master`, then push a matching tag:

   ```
   git tag v2.2.0
   git push origin v2.2.0
   ```

   The workflow builds and tests the program, sends it to SignPath, waits for the signed file and publishes the release with it.

Until `SIGNPATH_ORGANIZATION_ID` is set, the signing steps are skipped and the release gets the unsigned build, with a SmartScreen note in its description.

The SignPath step uses their published GitHub Action (`signpath/github-action-submit-signing-request@v1`). It has not been run yet, so check the input names against SignPath's documentation when setting it up.

## Other options

- **Certum Open Source code-signing certificate.** A low-cost certificate for individual open-source developers. The maintainer signs each release with `signtool` and a hardware token.
- **Microsoft Trusted Signing.** A low monthly fee, but only available in some countries.
- **Standard OV or EV certificates.** These cost hundreds per year.

If Windows Defender ever wrongly flags a release as malware, submit the file as a software developer at https://www.microsoft.com/wdsi/filesubmission.
