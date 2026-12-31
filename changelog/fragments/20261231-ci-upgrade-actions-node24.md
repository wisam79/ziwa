---
type: refactor
scope: infra
related_files:
  - .github/workflows/ci.yml:24
  - .github/workflows/release.yml:31
---
ترقية جميع إجراءات GitHub Actions إلى إصدارات Node 24 الرئيسية (`actions/checkout@v7`، `actions/setup-node@v7`، `actions/setup-dotnet@v6`، `actions/upload-artifact@v7`، `actions/attest-build-provenance@v4`، و`softprops/action-gh-release@v3`) لإزالة تحذيرات إيقاف Node.js 20 في مسارات CI والإصدار.
