#define _DARWIN_C_SOURCE
#include <errno.h>
#include <fcntl.h>
#include <stdbool.h>
#include <stddef.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mount.h>
#include <sys/stat.h>
#include <unistd.h>

_Static_assert(sizeof(struct statfs) == 2168, "Darwin ARM64 statfs size");
_Static_assert(offsetof(struct statfs, f_flags) == 64, "Darwin ARM64 mount flags offset");
_Static_assert(offsetof(struct statfs, f_fstypename) == 72, "Darwin ARM64 type name offset");
_Static_assert(MNT_LOCAL == 0x1000, "Darwin local volume flag");
_Static_assert((O_DIRECTORY | O_NOFOLLOW | O_CLOEXEC) == 0x01100100, "Darwin directory open flags");

static void require(bool satisfied, const char *step)
{
    if (!satisfied) {
        fprintf(stderr, "%s failed (errno=%d)\n", step, errno);
        exit(EXIT_FAILURE);
    }
}

static int sync_entry(const char *entry, const char *name, int fd, int command)
{
    int result;
    do {
        result = command == 0 ? fsync(fd) : fcntl(fd, command, 0);
    } while (result == -1 && errno == EINTR);

    int error = result == -1 ? errno : 0;
    printf("%s %s result=%d errno=%d (%s)\n", entry, name, result, error, strerror(error));
    return error;
}

static void expect_stage_bytes(int parent)
{
    const char payload[] = "owned journal payload";
    char actual[sizeof(payload)] = {0};
    int fd = openat(parent, "published", O_RDONLY | O_NOFOLLOW | O_CLOEXEC);
    require(fd >= 0, "open published payload");
    require(read(fd, actual, sizeof(actual)) == (ssize_t)sizeof(actual), "read published payload");
    require(memcmp(payload, actual, sizeof(payload)) == 0, "compare published payload");
    require(close(fd) == 0, "close published payload");
}

static void probe(int root, const char *operation, int command)
{
    const char payload[] = "owned journal payload";
    require(mkdirat(root, operation, S_IRWXU) == 0, "create independent case");
    int parent = openat(root, operation, O_RDONLY | O_DIRECTORY | O_NOFOLLOW | O_CLOEXEC);
    require(parent >= 0, "open parent descriptor");
    int stage = openat(parent, "stage", O_WRONLY | O_CREAT | O_EXCL | O_NOFOLLOW | O_CLOEXEC, S_IRUSR | S_IWUSR);
    require(stage >= 0, "open new stage descriptor");
    require(write(stage, payload, sizeof(payload)) == (ssize_t)sizeof(payload), "write staged payload");
    if (command == 0) {
        require(sync_entry("regular-file", operation, stage, command) == 0, "regular-file fsync control");
    } else {
        sync_entry("regular-file", operation, stage, command);
    }

    require(renameat(parent, "stage", parent, "published") == 0, "publish staged name");
    sync_entry("parent-after-rename", operation, parent, command);
    expect_stage_bytes(parent);
    require(unlinkat(parent, "published", 0) == 0, "remove published name");
    sync_entry("parent-after-unlink", operation, parent, command);
    errno = 0;
    require(faccessat(parent, "published", F_OK, 0) == -1 && errno == ENOENT, "removed path control");
    require(close(stage) == 0, "close stage");
    require(close(parent) == 0, "close parent");
    require(unlinkat(root, operation, AT_REMOVEDIR) == 0, "remove independent case");
    require(sync_entry("closed-fd-control", operation, -1, command) == EBADF, "invalid descriptor rejected");
}

int main(int argc, char **argv)
{
    require(argc == 2, "one disposable scratch directory");
    int root = open(argv[1], O_RDONLY | O_DIRECTORY | O_NOFOLLOW | O_CLOEXEC);
    require(root >= 0, "open disposable scratch directory");
    struct statfs volume;
    require(fstatfs(root, &volume) == 0, "inspect volume");
    printf("filesystem=%s local=%d\n", volume.f_fstypename, (volume.f_flags & MNT_LOCAL) != 0);
    require(strcmp(volume.f_fstypename, "apfs") == 0 && (volume.f_flags & MNT_LOCAL) != 0,
            "native local APFS");

    probe(root, "fsync", 0);
    probe(root, "F_FULLFSYNC", F_FULLFSYNC);
#ifdef F_BARRIERFSYNC
    probe(root, "F_BARRIERFSYNC", F_BARRIERFSYNC);
#else
    puts("F_BARRIERFSYNC not exposed by this SDK");
#endif
    require(close(root) == 0, "close disposable root");
    puts("Native syscall observations complete");
    return EXIT_SUCCESS;
}
