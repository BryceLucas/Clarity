cmake_minimum_required(VERSION 3.24)
project(ClarityNative LANGUAGES C)
include(FetchContent)
FetchContent_Declare(rnnoise
  URL https://codeload.github.com/xiph/rnnoise/tar.gz/refs/tags/v0.1
  URL_HASH SHA256=488f6d6eb5f021f18e14fd194150b264bd1798b24f3ac8d54a778ab95aebff61)
FetchContent_MakeAvailable(rnnoise)
set(src ${rnnoise_SOURCE_DIR}/src)
add_library(clarity_rnnoise_v1 SHARED
  ${src}/denoise.c ${src}/kiss_fft.c ${src}/pitch.c
  ${src}/celt_lpc.c ${src}/rnn.c ${src}/rnn_data.c)
target_include_directories(clarity_rnnoise_v1 PRIVATE ${rnnoise_SOURCE_DIR}/include)
target_compile_definitions(clarity_rnnoise_v1 PRIVATE RNNOISE_BUILD DLL_EXPORT _USE_MATH_DEFINES)
set_target_properties(clarity_rnnoise_v1 PROPERTIES C_STANDARD 11 PREFIX "")
if(WIN32)
  target_compile_definitions(clarity_rnnoise_v1 PRIVATE WIN32)
endif()
if(UNIX)
  target_link_libraries(clarity_rnnoise_v1 PRIVATE m)
endif()
install(TARGETS clarity_rnnoise_v1 RUNTIME DESTINATION . LIBRARY DESTINATION .)
install(FILES ${rnnoise_SOURCE_DIR}/COPYING DESTINATION . RENAME RNNoise-LICENSE.txt)
