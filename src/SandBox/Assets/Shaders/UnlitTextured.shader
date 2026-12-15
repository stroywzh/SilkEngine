{
  "vertexSource": "#version 330\nlayout (location = 0) in vec3 aPosition;\nlayout (location = 1) in vec3 aNormal;\nlayout (location = 2) in vec2 aUV;\nlayout(std140) uniform CameraFrame\n{\n    mat4 uViewProjection;\n};\nlayout(std140) uniform MeshDraw\n{\n    mat4 uWorld;\n    vec4 uColor;\n};\nout vec2 vUV;\nvoid main()\n{\n    vUV = aUV;\n    gl_Position = uViewProjection * (uWorld * vec4(aPosition, 1.0));\n}\n",
  "fragmentSource": "#version 330\nin vec2 vUV;\nuniform sampler2D uMainTexture;\nlayout(std140) uniform MeshDraw\n{\n    mat4 uWorld;\n    vec4 uColor;\n};\nout vec4 FragColor;\nvoid main()\n{\n    FragColor = texture(uMainTexture, vUV) * uColor;\n}\n"
}
