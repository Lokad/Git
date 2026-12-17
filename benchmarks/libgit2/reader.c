// Optional benchmark adapter for the stable SHA-1 libgit2 API.
// Keep the entire batch in C, including the lifetimes of all returned objects.
#include <git2.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

typedef struct {
    unsigned char *data;
    size_t used, capacity;
} output;

static int append(output *out, const void *data, size_t size)
{
    if (size > out->capacity - out->used)
        return -1;
    memcpy(out->data + out->used, data, size);
    out->used += size;
    return 0;
}

static int oid(output *out, const git_oid *id)
{
    return append(out, id->id, GIT_OID_SHA1_SIZE);
}

static int commit_data(output *out, const git_commit *commit)
{
    const char *message = git_commit_message_raw(commit);
    return oid(out, git_commit_id(commit)) ||
           oid(out, git_commit_tree_id(commit)) ||
           append(out, message, strlen(message) + 1);
}

static int walk(output *out, git_repository *repo, git_oid id)
{
    for (;;) {
        git_commit *commit = NULL;
        if (git_commit_lookup(&commit, repo, &id) < 0)
            return -1;
        int result = oid(out, git_commit_id(commit));
        int done = git_commit_parentcount(commit) == 0;
        if (!done)
            id = *git_commit_parent_id(commit, 0);
        git_commit_free(commit);
        if (result || done)
            return result;
    }
}

static int side(output *out, const git_diff_file *entry)
{
    unsigned char mode[2] = { (unsigned char)(entry->mode >> 8), (unsigned char)entry->mode };
    return append(out, mode, sizeof(mode)) ||
           (entry->mode && (oid(out, &entry->id) || append(out, entry->path, strlen(entry->path) + 1)));
}

static int diff(output *out, git_repository *repo, git_commit *before, git_commit *after, int full)
{
    git_tree *a = NULL, *b = NULL;
    git_diff *changes = NULL;
    git_diff_options options;
    if (full) {
        if (git_diff_options_init(&options, GIT_DIFF_OPTIONS_VERSION)) return -1;
        options.flags |= GIT_DIFF_INCLUDE_TYPECHANGE;
    }
    int result = git_commit_tree(&a, before) ||
                 git_commit_tree(&b, after) ||
                 git_diff_tree_to_tree(&changes, repo, a, b, full ? &options : NULL);
    if (!result) {
        size_t count = git_diff_num_deltas(changes);
        for (size_t i = 0; i < count && !result; ++i) {
            const git_diff_delta *delta = git_diff_get_delta(changes, i);
            const char *path = delta->new_file.path;
            result = full ? (side(out, &delta->old_file) || side(out, &delta->new_file)) :
                            append(out, path, strlen(path) + 1);
        }
    }
    git_diff_free(changes);
    git_tree_free(b);
    git_tree_free(a);
    return result;
}

static int blob(output *out, git_repository *repo, const git_oid *id)
{
    git_blob *value = NULL;
    if (git_blob_lookup(&value, repo, id) < 0)
        return -1;
    int result = append(out, git_blob_rawcontent(value), git_blob_rawsize(value));
    git_blob_free(value);
    return result;
}

static int file(output *out, git_repository *repo, git_commit *commit, const char *path, int contents)
{
    git_tree *tree = NULL;
    git_tree_entry *entry = NULL;
    int result = git_commit_tree(&tree, commit) || git_tree_entry_bypath(&entry, tree, path);
    if (!result) {
        const git_oid *id = git_tree_entry_id(entry);
        result = contents ? blob(out, repo, id) : oid(out, id);
    }
    git_tree_entry_free(entry);
    git_tree_free(tree);
    return result;
}

// Matches LibGit2Comparison.Query. All queries return the same byte layout as the managed reader.
enum query { OPEN, COMMIT, FIND, DIFF, WALK, BLOB, RELEASE, REFERENCE, RESOLVE, ENDPOINTS,
             HISTORY, RANGE, TOPOLOGICAL, PATHS, MISSING_PATH, EQUAL, RAW_SERIES, MISSING, FULL_DIFF };

static int history(output *out, git_repository *repo, enum query query,
                   const git_oid *tip, const git_oid *base, int limit)
{
    git_revwalk *walker = NULL;
    unsigned order = GIT_SORT_TIME | (query == TOPOLOGICAL ? GIT_SORT_TOPOLOGICAL : 0);
    int status = git_revwalk_new(&walker, repo) || git_revwalk_sorting(walker, order) ||
                 git_revwalk_push(walker, tip) || (query == RANGE && git_revwalk_hide(walker, base));
    while (!status && limit-- > 0) {
        git_oid id;
        status = git_revwalk_next(&id, walker);
        if (!status)
            status = oid(out, &id);
    }
    git_revwalk_free(walker);
    return status == GIT_ITEROVER ? 0 : status;
}

static int raw_series(output *out, git_repository *repo, const char *input, int count,
                      const git_oid *missing)
{
    git_odb *db = NULL;
    if (git_repository_odb(&db, repo))
        return -1;
    int status = 0;
    for (int i = 0; i < count && !status; ++i) {
        git_oid id;
        git_odb_object *object = NULL;
        if (!missing)
            git_oid_fromraw(&id, (const unsigned char *)input + (size_t)i * GIT_OID_SHA1_SIZE);
        status = git_odb_read(&object, db, missing ? missing : &id);
        if (missing)
            status = status == GIT_ENOTFOUND ? append(out, "\0", 1) : -1;
        else if (!status)
            status = append(out, git_odb_object_data(object), git_odb_object_size(object));
        git_odb_object_free(object);
    }
    git_odb_free(db);
    return status;
}

static int path_miss(output *out, git_commit *commit, const char *path)
{
    git_tree *tree = NULL;
    git_tree_entry *entry = NULL;
    if (git_commit_tree(&tree, commit))
        return -1;
    int status = git_tree_entry_bypath(&entry, tree, path);
    git_tree_entry_free(entry);
    git_tree_free(tree);
    return status == GIT_ENOTFOUND ? append(out, "\0", 1) : -1;
}

static int reference(output *out, git_repository *repo, const char *name)
{
    git_reference *ref = NULL;
    int status = git_reference_dwim(&ref, repo, name);
    if (status && status != GIT_ENOTFOUND)
        return -1;
    unsigned char found = status == 0;
    int result = append(out, &found, 1);
    if (found && !result) {
        const git_oid *target = git_reference_target(ref);
        result = target ? oid(out, target) : -1;
    }
    git_reference_free(ref);
    return result;
}

static int query_once(output *out, git_repository *repo, enum query query,
                      const git_oid *tip, const git_oid *base, const char *path, int limit)
{
    git_commit *a = NULL, *b = NULL;
    git_object *tag = NULL, *head = NULL;
    unsigned char bare;
    int result;
    switch (query) {
    case OPEN:
        bare = git_repository_is_bare(repo);
        return append(out, &bare, 1);
    case COMMIT:
        result = git_commit_lookup(&b, repo, tip) || commit_data(out, b);
        break;
    case FIND:
        result = git_commit_lookup(&b, repo, tip) || file(out, repo, b, path, 0);
        break;
    case HISTORY:
    case RANGE:
    case TOPOLOGICAL:
        return history(out, repo, query, tip, base, limit);
    case PATHS:
        result = 0;
        for (int i = 0; i < limit && !result; ++i) {
            git_commit *commit = NULL;
            result = git_commit_lookup(&commit, repo, tip) || file(out, repo, commit, path, 0);
            git_commit_free(commit);
            path += strlen(path) + 1;
        }
        return result;
    case MISSING_PATH:
        result = git_commit_lookup(&b, repo, tip) || path_miss(out, b, path);
        break;
    case RAW_SERIES:
        return raw_series(out, repo, path, limit, NULL);
    case MISSING:
        return raw_series(out, repo, path, 1, tip);
    case EQUAL:
        base = tip;
        /* fall through */
    case DIFF:
    case FULL_DIFF:
        result = git_commit_lookup(&a, repo, base) || git_commit_lookup(&b, repo, tip) ||
                 diff(out, repo, a, b, query == FULL_DIFF);
        break;
    case WALK:
        return walk(out, repo, *tip);
    case BLOB:
        return blob(out, repo, tip);
    case REFERENCE:
        return reference(out, repo, path);
    case RESOLVE:
        result = git_revparse_single(&head, repo, path) || oid(out, git_object_id(head));
        git_object_free(head);
        return result;
    case ENDPOINTS:
    case RELEASE:
        if (git_revparse_single(&tag, repo, "v1^{commit}") ||
            git_revparse_single(&head, repo, "main^{commit}")) {
            git_object_free(tag);
            git_object_free(head);
            return -1;
        }
        a = (git_commit *)tag;
        b = (git_commit *)head;
        result = commit_data(out, a) || commit_data(out, b);
        if (query == RELEASE && !result)
            result = file(out, repo, b, path, 1) || diff(out, repo, a, b, 0) ||
                     walk(out, repo, *git_commit_id(b));
        break;
    default:
        return -1;
    }
    git_commit_free(b);
    git_commit_free(a);
    return result;
}

int lokad_git_init(int *major, int *minor, int *patch)
{
    return git_libgit2_init() < 0 || git_libgit2_version(major, minor, patch);
}

void lokad_git_shutdown(void)
{
    git_libgit2_shutdown();
}

git_repository *lokad_git_open(const char *directory)
{
    git_repository *repo = NULL;
    return git_repository_open_bare(&repo, directory) < 0 ? NULL : repo;
}

void lokad_git_close(git_repository *repo)
{
    git_repository_free(repo);
}

int lokad_git_run(git_repository *warm, const char *directory, enum query query,
             const char *tip_hex, const char *base_hex, const char *path, int limit,
             unsigned char *buffer, int capacity, int count)
{
    git_oid tip, base;
    output out = { buffer, 0, (size_t)capacity };
    if (git_oid_fromstr(&tip, tip_hex) || git_oid_fromstr(&base, base_hex))
        return -1;
    for (int i = 0; i < count; ++i) {
        out.used = 0;
        git_repository *repo = warm ? warm : lokad_git_open(directory);
        int failed = !repo || query_once(&out, repo, query, &tip, &base, path, limit);
        if (failed) {
            const git_error *error = git_error_last();
            fprintf(stderr, "libgit2 query %d failed: %s\n", query, error ? error->message : "invalid output");
        }
        if (!warm)
            lokad_git_close(repo);
        if (failed)
            return -1;
    }
    return (int)out.used;
}

// Release replay interface. The generated caller holds two distinct version
// strings per update and publishes eight updates in a measurement pass.
typedef struct {
    git_oid ids[16];
    char versions[16][32];
    unsigned char count;
} version_cache;

static const char *version(version_cache *cache, git_repository *repo, git_commit *commit)
{
    git_tree *tree = NULL;
    git_blob *value = NULL;
    const char *text = NULL;
    if (git_commit_tree(&tree, commit))
        return NULL;
    const git_tree_entry *entry = git_tree_entry_byname(tree, "version");
    if (entry) {
        const git_oid *id = git_tree_entry_id(entry);
        unsigned i = 0;
        while (i < cache->count && !git_oid_equal(&cache->ids[i], id))
            ++i;
        if (i < cache->count)
            text = cache->versions[i];
        else if (i < 16 && !git_blob_lookup(&value, repo, id) &&
                 git_blob_rawsize(value) < sizeof(cache->versions[i])) {
            cache->ids[i] = *id;
            memcpy(cache->versions[i], git_blob_rawcontent(value), git_blob_rawsize(value));
            cache->versions[i][git_blob_rawsize(value)] = '\0';
            text = cache->versions[i];
            cache->count++;
        }
    }
    git_blob_free(value);
    git_tree_free(tree);
    return text;
}

static int current_run(output *out, version_cache *cache, git_repository *repo, const git_oid *tip)
{
    git_oid id = *tip, first = *tip;
    const char *current = NULL;
    for (;;) {
        git_commit *commit = NULL;
        if (git_commit_lookup(&commit, repo, &id))
            return -1;
        const char *value = version(cache, repo, commit);
        const git_oid *parent = git_commit_parent_id(commit, 0);
        int next = parent != NULL;
        if (next)
            id = *parent;
        if (value && (!current || !strcmp(current, value))) {
            current = value;
            first = *git_commit_id(commit);
        } else {
            next = 0;
        }
        git_commit_free(commit);
        if (!value)
            return -1;
        if (!next)
            return oid(out, &first) || append(out, current, strlen(current) + 1) ||
                   append(out, &cache->count, 1);
    }
}

static int describe(output *out, git_object *tip)
{
    git_describe_result *result = NULL;
    git_describe_options options;
    git_describe_format_options format;
    git_buf name = GIT_BUF_INIT;
    if (git_describe_options_init(&options, GIT_DESCRIBE_OPTIONS_VERSION) ||
        git_describe_format_options_init(&format, GIT_DESCRIBE_FORMAT_OPTIONS_VERSION))
        return -1;
    options.describe_strategy = GIT_DESCRIBE_TAGS;
    format.abbreviated_size = 0;
    int status = git_describe_commit(&result, tip, &options) ||
                 git_describe_format(&name, result, &format) ||
                 append(out, name.ptr, name.size + 1);
    git_buf_dispose(&name);
    git_describe_result_free(result);
    return status;
}

static int changes(output *out, git_repository *repo, const git_oid *start, const git_oid *tip)
{
    git_revwalk *walker = NULL;
    int status = git_revwalk_new(&walker, repo) || git_revwalk_sorting(walker, GIT_SORT_TIME) ||
                 git_revwalk_push(walker, tip) || git_revwalk_hide(walker, start);
    while (!status) {
        git_oid id;
        status = git_revwalk_next(&id, walker);
        if (status)
            break;
        git_commit *commit = NULL, *parent = NULL;
        status = git_commit_lookup(&commit, repo, &id);
        if (!status && git_commit_parentcount(commit) == 1) {
            status = git_commit_parent(&parent, commit, 0) || append(out, "\1", 1) ||
                     oid(out, &id) || diff(out, repo, parent, commit, 0) || append(out, "\0", 1);
        }
        git_commit_free(parent);
        git_commit_free(commit);
    }
    git_revwalk_free(walker);
    return status == GIT_ITEROVER ? append(out, "\0", 1) : -1;
}

version_cache *lokad_git_versions(void)
{
    return calloc(1, sizeof(version_cache));
}

void lokad_git_versions_free(version_cache *cache)
{
    free(cache);
}

int lokad_git_report(git_repository *repo, version_cache *cache, unsigned char *buffer, int capacity)
{
    output out = { buffer, 0, (size_t)capacity };
    git_object *release = NULL, *head = NULL;
    int status = git_revparse_single(&release, repo, "v1^{commit}") ||
                 git_revparse_single(&head, repo, "main^{commit}") ||
                 oid(&out, git_object_id(release)) || oid(&out, git_object_id(head)) ||
                 describe(&out, head) ||
                 changes(&out, repo, git_object_id(release), git_object_id(head)) ||
                 current_run(&out, cache, repo, git_object_id(head));
    git_object_free(head);
    git_object_free(release);
    return status ? -1 : (int)out.used;
}
