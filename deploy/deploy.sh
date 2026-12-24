#!/usr/bin/env bash
# Chạy TRÊN VM (workflow CI/CD đẩy vào qua ssh 'bash -s'). Sao lưu DB, lấy nhánh production, build, chạy lại, kiểm tra.
# Không bao giờ dùng `down -v`: lệnh đó xoá database.
set -euo pipefail

# Thân nằm trong hàm và chạy với </dev/null: bash đọc hết script trước, lệnh con không nuốt mất phần còn lại từ stdin.
main() {
  cd "$HOME/FinMate_BE"
  # SSH không tương tác không đọc ~/.bashrc; thiếu biến này compose chạy chế độ Development và mở cổng database.
  export COMPOSE_FILE=docker-compose.yml:docker-compose.prod.yml

  echo "== Sao lưu database =="
  local stamp
  stamp=$(date +%Y%m%d-%H%M%S)
  mkdir -p "$HOME/backups"
  chmod 700 "$HOME/backups"
  umask 077
  docker compose exec -T postgres-main pg_dump -U finmate -Fc finmate_main > "$HOME/backups/main-$stamp.dump"
  docker compose exec -T postgres-ai pg_dump -U finmate -Fc finmate_ai > "$HOME/backups/ai-$stamp.dump"
  find "$HOME/backups" -name '*.dump' -mtime +14 -delete
  umask 022

  echo "== Lấy code =="
  git fetch origin production
  git checkout production
  git merge --ff-only origin/production
  # /version trả mã này.
  APP_COMMIT=$(git rev-parse --short HEAD)
  export APP_COMMIT

  echo "== Build và chạy =="
  docker compose config -q
  docker compose build
  docker compose up -d

  echo "== Kiểm tra backend =="
  curl -fsS --retry 30 --retry-delay 5 --retry-all-errors -o /dev/null http://127.0.0.1:8080/health/ready
  docker image prune -f
  echo "Deploy xong: $(git log -1 --format='%h %s')"
}

main </dev/null
