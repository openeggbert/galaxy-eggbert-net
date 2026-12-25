#!/bin/sh
# dotnet on at most three CPU cores: tools/dotnet3.sh build|test|run ...
# No compiler server and no reused nodes: those would run outside of the limit.
export DOTNET_PROCESSOR_COUNT=3 MSBUILDDISABLENODEREUSE=1 UseSharedCompilation=false
exec taskset -c 0-2 dotnet "$@"
