# Code signing policy

Status: preparation only. SignPath Foundation has not approved this project, and current builds are unsigned.

Only Profile Wizard artifacts built from this project's reviewed source are intended to be signed. Glary Utilities, WizTree, and their binaries are not included in public release artifacts and must not be re-signed as Profile Wizard.

The CI workflow builds the no-image app-only executable (ZIP engine, no third-party binaries), runs synthetic core/UI checks, verifies the app-only artifact set, and uploads the reviewed files. It has no signing key or signing credential, and it does not publish a release automatically.

Maintainer and proposed release-signing approver: [Brennen Cavish (bcavish-kbt)](https://github.com/bcavish-kbt). Account MFA has been confirmed enabled. Separate reviewer assignments remain to be arranged before applying for signing, as required by the provider. Signing requests will require human approval under the approved provider policy. Do not add a signing API credential to this repository.

After acceptance, configure the organization's assigned SignPath project/artifact/signing-policy identifiers, source-to-artifact verification, and required release approvals. Add provider attribution only once accurate, and link the actual contributor and approver accounts. The application must continue to disclose system changes before profile restoration or deletion.

Privacy: this program will not transfer information to other networked systems unless specifically requested by the operator. See PRIVACY.md.

Provider requirements: https://signpath.org/terms.html
