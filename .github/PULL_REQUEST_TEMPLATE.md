## Summary

What changed and why?

## Testing

- [ ] `.\build.ps1 -Test` passes (core + Windows smoke tests)
- [ ] Tested manually on: <!-- Windows build, app, mouse/connection -->

## Checklist

- [ ] The hook callback still never blocks and fails open.
- [ ] Config edits preserve comments and unrelated keys.
- [ ] No config key, default or profile constant changed without a note.
- [ ] Docs updated for user-visible behaviour.
- [ ] New tests cover the change (or the reason is explained).
