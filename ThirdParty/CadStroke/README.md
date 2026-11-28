# CadStroke

These unmodified shader includes come from CadStroke, revision
`cca2ed94b403b701e8092a4a59a2df84b4bfd9c1`, directory `shaders/common`.
ForesTycoon.Rendering embeds them at build time. The OpenGL world renderer
uses the solid segment expansion and pixel coverage functions. The adapter
clips homogeneous world endpoints and converts the result to the engine's
straight-alpha blend convention.
