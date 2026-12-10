# Builds the demo: ctrlgen generates each model's C++ into build/gen as the first step, then the demo, the tests and an exe per node the vehicle's manifest lists compile, and the vehicle's link budget is checked.
#
# Usage: ./build.sh at the top, which runs make -C src_demo -j; or make -C src_demo [-j], CXX=clang++ or clean

# Paths are relative to this folder, and what the build writes goes to the repository's build folder.
ifneq ($(abspath $(dir $(lastword $(MAKEFILE_LIST)))),$(CURDIR))
$(error run it from its folder: ./build.sh, or make -C src_demo)
endif

ROOT := ..
OUT := $(ROOT)/build
GEN := $(OUT)/gen
OBJ := $(OUT)/obj
EXE := $(OUT)/exe/Linux
SCRIPTS := $(ROOT)/tools/scripts

# Each model and the root namespace its generated code goes in, which ctrlgen writes under build/gen/<namespace, lowercased>.
MANIFEST := rocket_manifest.yaml
NAMESPACE := Demo
VEHICLE := rocket
CHECK := platform/linux/tests/configs/check_manifest.yaml
CHECK_NAMESPACE := Check
DEMO_GEN := $(GEN)/$(shell echo $(NAMESPACE) | tr '[:upper:]' '[:lower:]')

CPPFLAGS := -I. -I$(GEN) -MMD -MP
CXXFLAGS := -O2 -g -Wall -Wextra -std=c++20 -fno-exceptions -fno-rtti

.DELETE_ON_ERROR:
.SECONDEXPANSION:
.PHONY: all clean

all: $(EXE)/Demo/Demo $(EXE)/Tests/Tests $(OUT)/budget/$(MANIFEST:.yaml=.txt) $(ROOT)/compile_commands.json

clean:
	rm -rf $(GEN) $(OBJ) $(OUT)/exe $(OUT)/budget $(ROOT)/compile_commands.json

# Generation: each model again whenever one of its files or ctrlgen's sources change; ctrlgen leaves an unchanged file's timestamp alone, so only what includes a changed header recompiles.
CTRLGEN := $(shell find $(ROOT)/tools/ctrlgen $(ROOT)/tools/Directory.Build.props \( -name '*.cs' -o -name '*.csproj' -o -name '*.props' \))
CHECK_MODELS := $(shell find $(dir $(CHECK)) -name '*.yaml' -o -name '*.gen')
DEMO_MODELS := $(filter-out $(CHECK_MODELS),$(patsubst ./%,%,$(shell find . -name '*.yaml' -o -name '*.gen')))

$(GEN)/demo.stamp: $(DEMO_MODELS) $(CTRLGEN)
	$(SCRIPTS)/generate.sh $(abspath $(MANIFEST)) $(NAMESPACE)
	@touch $@

$(GEN)/check.stamp: $(CHECK_MODELS) $(CTRLGEN)
	$(SCRIPTS)/generate.sh $(abspath $(CHECK)) $(CHECK_NAMESPACE)
	@touch $@

# The vehicle's nodes, from the model.json ctrlgen writes; make generates both models to remake this file, then reads it, so nothing compiles before generation is done.
$(GEN)/nodes.mk: $(GEN)/demo.stamp $(GEN)/check.stamp
	@python3 -c 'import json, sys; print("NODES :=", " ".join(json.load(open(sys.argv[1]))["vehicle"]["nodes"]))' $(DEMO_GEN)/model.json > $@

ifneq ($(MAKECMDGOALS),clean)
include $(GEN)/nodes.mk
endif

# The link budget of each service whose entry names a limit, which fails the build past it.
$(OUT)/budget/%.txt: $(GEN)/demo.stamp
	$(SCRIPTS)/budget.sh $(abspath $(MANIFEST))

# Sources: the portable runtime and the Linux platform beneath every program, then each program's own.
BASE := $(wildcard runtime/*.cpp) $(addprefix platform/linux/,Platform.cpp Udp.cpp Shared.cpp)
CALCS := $(wildcard calc/*.cpp nodes/*/calc/*.cpp platform/linux/boards/pyro/*.cpp)
DEMO := $(BASE) $(CALCS) $(wildcard sim/*.cpp) platform/linux/Main.cpp
TESTS := $(BASE) $(wildcard platform/linux/tests/*.cpp platform/linux/tests/configs/nodes/*/calc/*.cpp) calc/Fresh.cpp
NODE := $(BASE) $(CALCS)

objects = $(patsubst %.cpp,$(OBJ)/$(1)/%.o,$(2))
DEMO_OBJS := $(call objects,Demo,$(DEMO))
TESTS_OBJS := $(call objects,Tests,$(TESTS))
NODE_OBJS := $(call objects,$(VEHICLE),$(NODE))
NODE_EXES := $(foreach node,$(NODES),$(EXE)/$(VEHICLE)/$(node)/$(node))
OBJS := $(DEMO_OBJS) $(TESTS_OBJS) $(NODE_OBJS) $(NODES:%=$(OBJ)/$(VEHICLE)/%/NodeMain.o)

# Each node's exe shares every calc and the pyro board, which the linker drops where the node runs none of it, and names its own program.
$(OBJ)/Demo/%.o: DEFINES = -DCONTROL_PROGRAM=\"sim/Program.h\"
$(OBJ)/$(VEHICLE)/%.o: CXXFLAGS += -ffunction-sections -fdata-sections
$(OBJ)/$(VEHICLE)/%/NodeMain.o: DEFINES = -DCONTROL_PROGRAM=\"$(notdir $(DEMO_GEN))/$*/Program.h\"

all: $(NODE_EXES)

$(EXE)/Demo/Demo: $(DEMO_OBJS)
	@mkdir -p $(@D)
	$(CXX) $(CXXFLAGS) $^ -o $@

$(EXE)/Tests/Tests: $(TESTS_OBJS)
	@mkdir -p $(@D)
	$(CXX) $(CXXFLAGS) $^ -o $@ -lz

$(NODE_EXES): $(NODE_OBJS) $(OBJ)/$(VEHICLE)/$$(@F)/NodeMain.o
	@mkdir -p $(@D)
	$(CXX) $(CXXFLAGS) $^ -o $@ -Wl,--gc-sections

# A compile, which also writes the line compile_commands.json gives an editor for its source.
compile = $(CXX) $(CPPFLAGS) $(CXXFLAGS) $(DEFINES) -c $< -o $@
json = $(subst ",\",$(subst \,\\,$(1)))
define build
@mkdir -p $(@D)
$(compile)
@printf '%s\n' '{ "directory": "$(CURDIR)", "file": "$<", "command": "$(call json,$(compile))" }' > $(@:.o=.json)
endef

$(OBJ)/Demo/%.o: %.cpp
	$(build)

$(OBJ)/Tests/%.o: %.cpp
	$(build)

$(OBJ)/$(VEHICLE)/%.o: %.cpp
	$(build)

$(OBJ)/$(VEHICLE)/%/NodeMain.o: platform/linux/NodeMain.cpp
	$(build)

$(ROOT)/compile_commands.json: $(OBJS)
	@{ echo '['; sed '$$!s/$$/,/' $(OBJS:.o=.json); echo ']'; } > $@

-include $(OBJS:.o=.d)
