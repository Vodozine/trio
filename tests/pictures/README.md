# Legacy painter fixtures

`icon.png` and `cat.png` were rendered at 256 × 256 from the workspace's
original private `SubstrateForm.DrawShapes` on 26 September 2026, before the
glass/drawing extraction. They retain the original paint order and defaults.

`PictureTests` compares every pixel against the shared painter. Do not refresh
these from the new implementation just to make a failure pass. Both `.trio`
sources are under `fields/`; test output is under `artifacts/pictures/checks/`.
