# Builds the vehicle: ctrlgen generates its model's C++ into build/gen/<namespace> first, then an exe per node the manifest lists compiles to build/exe/<namespace>/<node>.
#
# Usage: ./build.sh at the top, which runs this for every vehicle; or make -C src_falcon [-j], CXX=clang++ or clean

# Paths are relative to this folder, and what the build writes goes to the repository's build folder.
ifneq ($(abspath $(dir $(lastword $(MAKEFILE_LIST)))),$(CURDIR))
$(error run it from its folder: ./build.sh, or make -C src_falcon)
endif

MANIFEST := falcon9_manifest.yaml
NAMESPACE := falcon

OUT := ../build
GEN := $(OUT)/gen
OBJ := $(OUT)/obj/$(NAMESPACE)
EXE := $(OUT)/exe/$(NAMESPACE)
PLATFORM := ../src/platform/linux

COMPILE = $(CXX) -I. -I../inc -I../src -I$(GEN) -MMD -MP -O2 -g -Wall -Wextra -std=c++20 -fno-exceptions -fno-rtti

MAKEFLAGS += --no-builtin-rules
.PRECIOUS: $(OBJ)/main/%.o
.PHONY: all nodes clean FORCE

# Writes a list to the file being made when the file does not hold it already, so what depends on the file is made again only when the list changes: a file deleted is in no list of what is newer.
define record
$(shell mkdir -p $(@D))$(file >$@.new,$(1))
@if cmp -s $@.new $@; then rm $@.new; else mv $@.new $@; fi
endef

# Generation: the model again whenever one of its files or ctrlgen's sources change, or one is added or deleted; ctrlgen leaves an unchanged file's timestamp alone, so only what includes a changed header recompiles. Make then runs itself again to read what was generated, so nothing compiles before generation is done.
MODEL := $(shell find . ../tools/ctrlgen -name '*.yaml' -o -name '*.cs' -o -name '*.csproj')

all: $(GEN)/$(NAMESPACE).stamp
	@$(MAKE) --no-print-directory nodes

$(GEN)/$(NAMESPACE).stamp: $(MODEL) $(OBJ)/model.list
	../tools/scripts/ctrlgen.sh "$(CURDIR)/$(MANIFEST)" -o build/gen -n $(NAMESPACE)
	@touch $@

$(OBJ)/model.list: FORCE
	$(call record,$(MODEL))

clean:
	rm -rf $(GEN)/$(NAMESPACE) $(GEN)/$(NAMESPACE).stamp $(OBJ) $(EXE) ../compile_commands.json

# Sources: every block of the vehicle; the Linux platform beneath every program and this vehicle's boards on it, both shared in ../src; and what ctrlgen generated. The portable runtime in ../inc is headers alone. The vehicle's nodes are the ones ctrlgen wrote a Program.h for.
SOURCES := $(shell find blocks nodes/*/blocks -name '*.cpp')
SHARED := $(filter-out $(PLATFORM)/Main.cpp,$(wildcard $(PLATFORM)/*.cpp)) $(shell find $(PLATFORM)/boards/$(NAMESPACE) -name '*.cpp')
GENERATED := $(shell find $(GEN)/$(NAMESPACE) -name '*.cpp' 2>/dev/null)
NODES := $(patsubst $(GEN)/$(NAMESPACE)/%/Program.h,%,$(wildcard $(GEN)/$(NAMESPACE)/*/Program.h))
OBJECTS := $(SOURCES:%.cpp=$(OBJ)/%.o) $(SHARED:$(PLATFORM)/%.cpp=$(OBJ)/platform/%.o) $(GENERATED:$(GEN)/%.cpp=$(OBJ)/gen/%.o)

# The exe folder holds the vehicle's nodes and nothing else, since what flies the vehicle runs every program in it: a node renamed or dropped from the manifest loses its program.
nodes: $(NODES:%=$(EXE)/%) ../compile_commands.json
	@[ -z "$(NODES)" ] || for f in $(EXE)/* $(OBJ)/main/*; do case " $(NODES:%=$(EXE)/%) $(NODES:%=$(OBJ)/main/%.o) $(NODES:%=$(OBJ)/main/%.d) " in *" $$f "*) ;; *) [ ! -f "$$f" ] || rm -f "$$f" ;; esac; done

# Each node's exe links one library of every source, from which the linker takes what the node runs, and its own main, compiled with the node's folder on the include path so Program.h is its own.
$(EXE)/%: $(OBJ)/main/%.o $(OBJ)/$(NAMESPACE).a
	@mkdir -p $(@D)
	$(CXX) $^ -o $@

# The library is made again when a source is added or deleted, so it never holds what a deleted source left.
$(OBJ)/$(NAMESPACE).a: $(OBJECTS) $(OBJ)/objects.list
	@rm -f $@
	$(AR) rcs $@ $(OBJECTS)

$(OBJ)/objects.list: FORCE
	$(call record,$(OBJECTS))

# Everything compiles again when the compiler or its flags change.
$(OBJECTS) $(NODES:%=$(OBJ)/main/%.o): $(OBJ)/compile.flags

$(OBJ)/compile.flags: FORCE
	$(call record,$(COMPILE))

FORCE:

$(OBJ)/main/%.o: $(PLATFORM)/Main.cpp
	@mkdir -p $(@D)
	$(COMPILE) -I$(GEN)/$(NAMESPACE)/$* -c $< -o $@

$(OBJ)/platform/%.o: $(PLATFORM)/%.cpp
	@mkdir -p $(@D)
	$(COMPILE) -c $< -o $@

$(OBJ)/gen/%.o: $(GEN)/%.cpp
	@mkdir -p $(@D)
	$(COMPILE) -c $< -o $@

$(OBJ)/%.o: %.cpp
	@mkdir -p $(@D)
	$(COMPILE) -c $< -o $@

# Every source the build compiles, for an editor: this vehicle's part, then every vehicle's parts joined at the top of the repository.
$(OBJ)/compile_commands.part: $(SOURCES) $(SHARED) $(GENERATED) $(PLATFORM)/Main.cpp
	@mkdir -p $(@D)
	@for f in $^; do echo "{ \"directory\": \"$(CURDIR)\", \"file\": \"$$f\", \"command\": \"$(COMPILE) -I$(GEN)/$(NAMESPACE)/$(firstword $(NODES)) -c $$f\" },"; done > $@

../compile_commands.json: $(OBJ)/compile_commands.part
	@cat $(OUT)/obj/*/compile_commands.part | sed '1s/^/[/; $$s/,$$/]/' > $@

-include $(OBJECTS:.o=.d) $(NODES:%=$(OBJ)/main/%.d)
